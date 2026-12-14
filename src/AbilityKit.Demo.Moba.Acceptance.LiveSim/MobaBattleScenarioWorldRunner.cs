using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Ability.FrameSync;
using AbilityKit.BattleScenario;
using AbilityKit.EnvironmentModel;
using AbilityKit.Demo.Moba.Acceptance;
using AbilityKit.Demo.Moba.Acceptance.LiveSim;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EnvironmentModel;
using AbilityKit.Game.Test.UnitTest;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.BattleScenario;

/// <summary>
/// MOBA 战斗流程的世界执行核心（纯 .NET）：把玩法中立的 <see cref="TestScenario"/> 翻译成完整 acceptance 期望，
/// 再复用 <see cref="LiveSimSetupActionExecutor"/> + <see cref="LiveSimTimelineRunner"/> 在真实 console 逻辑世界里
/// 装配真实英雄（属性+技能）、跑完整时间线、采 trace + 状态观测，最后 <see cref="AcceptanceVerifier.VerifyWithObservations"/> 判 verdict。
/// 无断言时 smoke（跑通即通过）。
/// </summary>
public sealed partial class MobaBattleScenarioWorldRunner
{
    public static BattleScenarioRunResult Run(TestScenario scenario) => RunDetailed(scenario).Result;

    public static MobaBattleScenarioRunOutcome RunDetailed(TestScenario scenario) => RunDetailed(scenario, null);

    internal static MobaBattleScenarioRunOutcome RunDetailed(TestScenario scenario,
        Action<LiveSimSetupActionExecutor, int>? observeTick,
        Action<BattleDiagnosticSessionSnapshot>? captureDiagnosticSnapshot = null,
        Action<Exception>? reportDiagnosticFailure = null,
        Action<LiveSimSetupActionExecutor>? beforeTimeline = null)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));
        TestScenarioValidator.ThrowIfInvalid(scenario);
        var execution = scenario.ResolveExecution();
        var predictionBackend = MobaBattleScenarioPredictionRunner.ResolveBackend(scenario);
        ValidateCommands(scenario.Commands);
        using var bootstrapper = Boot();
        var services = bootstrapper.RuntimeServices!;
        if (captureDiagnosticSnapshot != null)
            try
            {
                var control = services.Resolve<IMobaBattleDiagnosticCaptureControl>();
                control.CaptureMode = BattleDiagnosticCaptureMode.Full;
                control.EnabledChannels = BattleDiagnosticEventChannel.All;
                control.StateSampleIntervalFrames = 1;
            }
            catch (Exception error) when (reportDiagnosticFailure != null)
            {
                reportDiagnosticFailure(error);
                captureDiagnosticSnapshot = null;
            }
        services.TryResolve<MobaTraceRegistry>(out var trace);
        services.TryResolve<IFrameTime>(out var frameClock);
        using var traceCapture = new MobaAcceptanceTraceCapture(trace, frameClock);
        var expectation = ToExpectation(scenario);
        var executor = new LiveSimSetupActionExecutor(bootstrapper);
        executor.AfterTick = observeTick;
        executor.FixedDelta = 1f / execution.TickRate;

        var envEntities = BindEnvironment(scenario, bootstrapper.RuntimeServices!);
        PlaceObstacles(scenario, bootstrapper.RuntimeServices!);
        AssembleActors(expectation, executor);
        foreach (var setupAction in expectation.setupActions ?? Array.Empty<MobaAcceptanceSetupActionExpectation>())
            executor.Execute(setupAction);
        beforeTimeline?.Invoke(executor);
        var timelineRunner = new LiveSimTimelineRunner(bootstrapper, executor);
        double simulatedMs;
        LiveSimVirtualNetworkRunResult? networkRun = null;
        if (scenario.Commands.Any(command => command.Name.StartsWith("gm.", StringComparison.Ordinal)))
        {
            simulatedMs = timelineRunner.RunScenarioInputs(scenario);
        }
        else if (scenario.Commands.Count > 0)
        {
            networkRun = new LiveSimVirtualNetworkTimelineRunner(executor, timelineRunner).Run(
                expectation.timeline ?? Array.Empty<MobaAcceptanceTimelineStepExpectation>(),
                scenario.Commands,
                scenario.Seed,
                execution.MaxDurationMs);
            simulatedMs = networkRun.SimulationFinishedAtMs;
        }
        else
        {
            simulatedMs = timelineRunner.Run(
                expectation.timeline ?? Array.Empty<MobaAcceptanceTimelineStepExpectation>(),
                execution.MaxDurationMs);
        }
        simulatedMs = CompleteExecution(executor, execution, simulatedMs);
        if (captureDiagnosticSnapshot != null)
            try
            {
                captureDiagnosticSnapshot(services.Resolve<IMobaBattleDiagnosticSnapshotCapture>().CaptureSnapshot());
            }
            catch (Exception error) when (reportDiagnosticFailure != null)
            {
                reportDiagnosticFailure(error);
            }

        var assertions = scenario.Expectations as MobaBattleScenarioAssertions;
        BattleScenarioPredictionRunResult? predictionRun = null;
        MobaPredictionAssertionResult? predictionVerdict = null;
        if ((assertions?.Prediction.Count ?? 0) > 0)
        {
            predictionRun = MobaBattleScenarioPredictionRunner.Run(scenario, predictionBackend);
            predictionVerdict = BattleScenarioPredictionRunner.Verify(
                assertions!.Prediction,
                predictionRun);
        }

        var records = traceCapture.Capture(scenario.CaseId, out var traceEvidence);
        var traceNodes = ToTraceNodes(records);
        var summary = $"actors={scenario.Actors.Count}, timeline={scenario.Timeline.Count}, traceNodes={records.Length}, " +
                      $"tickRate={execution.TickRate}, simulatedMs={simulatedMs:F3}";
        if (!string.IsNullOrEmpty(scenario.EnvironmentProfileId))
            summary += $", env={scenario.EnvironmentProfileId}({envEntities}个)";
        if (networkRun != null)
        {
            var dropped = networkRun.Stats.InboundDropped + networkRun.Stats.OutboundDropped;
            summary += $", virtualNetwork={networkRun.TimelinePacketsDelivered}/{networkRun.TimelinePacketsQueued}" +
                       $", dropped={dropped}, seed={scenario.Seed}, virtualMs={networkRun.FinishedAtMs}";
        }
        if (predictionRun != null)
        {
            summary += $", syncBackend={predictionRun.BackendId}, prediction={predictionRun.ConfirmedFrame}/{predictionRun.PredictedFrame}" +
                       $", mismatch={predictionRun.Mismatches}, rollback={predictionRun.Rollbacks}" +
                       $", finalHash={predictionRun.FinalStateHash}";
        }

        var fingerprint = ComputeDeterminismFingerprint(
            scenario, executor, bootstrapper.Context.LastFrame, traceNodes, networkRun?.Trace, predictionRun);
        summary += $", fingerprint={fingerprint.Substring(0, 12)}";

        var hasGameplayAssertions = HasAssertions(expectation);
        if (!hasGameplayAssertions && predictionVerdict == null)
            return CreateOutcome(true, summary, traceNodes, records, null, networkRun, predictionRun, null, fingerprint);

        MobaAcceptanceSummary? verdict = null;
        var assertionFailures = new List<BattleScenarioAssertionFailure>();
        var passed = true;
        if (hasGameplayAssertions)
        {
            var observations = executor.CaptureObservations(expectation);
            verdict = AcceptanceVerifier.VerifyWithObservations(expectation, records, observations, traceEvidence: traceEvidence,
                reportTraceFailure: (forbidden, index, actual) =>
                {
                    var condition = (forbidden ? expectation.mustNotContain : expectation.mustContain)[index];
                    var subject = (condition.configId > 0 ? $"{condition.kind}（配置 {condition.configId}）" : condition.kind) +
                        (condition.underEffectId > 0 ? $" · 效果 {condition.underEffectId} 范围内" : string.Empty);
                    var minimum = Math.Max(1, condition.minCount);
                    var expected = forbidden ? "不得出现" : condition.maxCount > 0
                        ? $"应出现 {minimum}–{condition.maxCount} 次" : $"至少出现 {minimum} 次";
                    assertionFailures.Add(new BattleScenarioAssertionFailure
                    {
                        Group = forbidden ? "mustNotContain" : "mustContain",
                        Index = index,
                        Expected = $"{subject} · {expected}",
                        Actual = actual.HasValue ? $"实际观测 {actual.Value} 次" : "证据不足，无法证明未出现",
                    });
                });
            passed &= verdict.result.passed;
            if (!verdict.result.passed)
            {
                if (verdict.coverage.forbiddenTraceEvidenceInsufficient)
                    summary += $", traceIncomplete={traceEvidence.reason ?? "capture not verified"}";
                if (!string.IsNullOrEmpty(verdict.coverage.missingTraceNodes))
                    summary += $", missing={verdict.coverage.missingTraceNodes}";
                if (!string.IsNullOrEmpty(verdict.coverage.unexpectedTraceNodes))
                    summary += $", unexpected={verdict.coverage.unexpectedTraceNodes}";
                if (!string.IsNullOrEmpty(verdict.coverage.missingStates))
                    summary += $", missingStates={verdict.coverage.missingStates}";
                if (!string.IsNullOrEmpty(verdict.coverage.missingContexts))
                    summary += $", missingContexts={verdict.coverage.missingContexts}";
                if (!string.IsNullOrEmpty(verdict.coverage.missingRelationships))
                    summary += $", missingRelationships={verdict.coverage.missingRelationships}";
            }
        }
        if (predictionVerdict != null)
        {
            passed &= predictionVerdict.Passed;
            if (!predictionVerdict.Passed)
                summary += $", syncFailures={string.Join(" | ", predictionVerdict.Failures)}";
        }
        summary += $", verdict={(passed ? "PASSED" : "FAILED")}";
        return CreateOutcome(
            passed,
            summary,
            traceNodes,
            records,
            verdict,
            networkRun,
            predictionRun,
            predictionVerdict,
            fingerprint,
            assertionFailures);
    }

    private static double CompleteExecution(
        LiveSimSetupActionExecutor executor,
        TestExecutionSpec execution,
        double simulatedMs)
    {
        var normalEndMs = execution.EndCondition.Kind == TestEndConditionKinds.Duration
            ? execution.EndCondition.DurationMs
            : simulatedMs;
        if (simulatedMs > normalEndMs + 1e-6d)
            throw new TimeoutException(
                $"BattleScenario timeline reached t={simulatedMs:F3}ms after its normal end at t={normalEndMs}ms.");
        if (normalEndMs > simulatedMs)
            simulatedMs += executor.TickMilliseconds(normalEndMs - simulatedMs);

        EnsureWithinMaxDuration(simulatedMs, execution.MaxDurationMs);

        if (simulatedMs + execution.SettleDurationMs > execution.MaxDurationMs + 1e-6d)
            throw new TimeoutException(
                $"BattleScenario settle window exceeds maxDurationMs={execution.MaxDurationMs} " +
                $"from t={simulatedMs:F3}ms.");
        simulatedMs += executor.TickMilliseconds(execution.SettleDurationMs);
        EnsureWithinMaxDuration(simulatedMs, execution.MaxDurationMs);
        return simulatedMs;
    }

    private static void EnsureWithinMaxDuration(double simulatedMs, int maxDurationMs)
    {
        if (simulatedMs > maxDurationMs + 1e-6d)
            throw new TimeoutException(
                $"BattleScenario simulation exceeded maxDurationMs={maxDurationMs} at t={simulatedMs:F3}ms.");
    }

    public static MobaBattleScenarioDeterminismResult VerifyDeterminism(TestScenario scenario)
    {
        var first = RunDetailed(scenario);
        var second = RunDetailed(scenario);
        return new MobaBattleScenarioDeterminismResult
        {
            First = first,
            Second = second,
            Matches = string.Equals(first.DeterminismFingerprint, second.DeterminismFingerprint,
                StringComparison.Ordinal),
        };
    }

    private static MobaBattleScenarioRunOutcome CreateOutcome(
        bool passed,
        string summary,
        BattleScenarioTraceNode[] traceNodes,
        MobaAcceptanceTraceRecord[] traceRecords,
        MobaAcceptanceSummary? verdict,
        LiveSimVirtualNetworkRunResult? networkRun,
        BattleScenarioPredictionRunResult? predictionRun,
        MobaPredictionAssertionResult? predictionVerdict,
        string fingerprint,
        IReadOnlyList<BattleScenarioAssertionFailure>? assertionFailures = null)
    {
        return new MobaBattleScenarioRunOutcome
        {
            Result = new BattleScenarioRunResult { Passed = passed, Summary = summary, AssertionFailures = assertionFailures },
            TraceNodes = traceNodes,
            TraceRecords = traceRecords,
            Summary = verdict,
            NetworkTrace = networkRun?.Trace ?? Array.Empty<string>(),
            PredictionTrace = predictionRun?.StateTrace ?? Array.Empty<string>(),
            Prediction = predictionRun,
            PredictionFailures = predictionVerdict?.Failures ?? Array.Empty<string>(),
            DeterminismFingerprint = fingerprint,
        };
    }

    private static void ValidateCommands(IReadOnlyList<TestCommand> commands)
    {
        foreach (var command in commands)
        {
            if (!command.Name.StartsWith("network.", StringComparison.Ordinal) &&
                !AbilityKit.Game.Battle.Testing.MobaScenarioInput.TryBind(command, out _))
                throw new InvalidOperationException(
                    $"Unsupported BattleScenario command '{command.Name}' atMs={command.AtMs}.");
        }
    }

    private static string ComputeDeterminismFingerprint(
        TestScenario scenario,
        LiveSimSetupActionExecutor executor,
        int finalFrame,
        IReadOnlyList<BattleScenarioTraceNode> traceNodes,
        IReadOnlyList<string>? networkTrace,
        BattleScenarioPredictionRunResult? predictionRun)
    {
        var text = new StringBuilder(1024);
        text.Append("seed=").Append(scenario.Seed).Append(";frame=").Append(finalFrame).AppendLine();
        foreach (var node in traceNodes
                     .OrderBy(node => node.Frame)
                     .ThenBy(node => node.Kind, StringComparer.Ordinal)
                     .ThenBy(node => node.ConfigId))
        {
            text.Append("trace|").Append(node.Frame).Append('|').Append(node.Kind).Append('|')
                .Append(node.ConfigId).AppendLine();
        }

        foreach (var actor in scenario.Actors.OrderBy(actor => actor.Alias, StringComparer.Ordinal))
        {
            if (!executor.TryGetActorId(actor.Alias, out var actorId)) continue;
            var position = executor.GetActorPosition(actorId);
            text.Append("actor|").Append(actor.Alias).Append('|')
                .Append(executor.GetActorHp(actorId).ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(executor.GetActorMana(actorId).ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(executor.GetActorMaxHp(actorId).ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(executor.GetActorMaxMana(actorId).ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(executor.GetActorTeamId(actorId)).Append('|')
                .Append(position.X.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(position.Y.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(position.Z.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(executor.CountActorBuffs(actorId)).AppendLine();
        }

        if (networkTrace != null)
            foreach (var entry in networkTrace) text.Append("network|").Append(entry).AppendLine();

        if (predictionRun != null)
        {
            text.Append("prediction|").Append(predictionRun.DeterminismFingerprint).Append('|')
                .Append(predictionRun.FinalStateHash).Append('|')
                .Append(predictionRun.Mismatches).Append('|')
                .Append(predictionRun.Rollbacks).Append('|')
                .Append(predictionRun.ConfirmedFrame).Append('|')
                .Append(predictionRun.PredictedFrame).AppendLine();
            foreach (var entry in predictionRun.StateTrace)
                text.Append("prediction-state|").Append(entry).AppendLine();
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static BattleScenarioTraceNode[] ToTraceNodes(MobaAcceptanceTraceRecord[] records) =>
        records.Select(r => new BattleScenarioTraceNode
        {
            Id = r.nodeId,
            ParentId = r.parentId,
            RootId = r.rootId,
            Kind = r.kind ?? string.Empty,
            ConfigId = r.configId,
            Frame = r.frame,
        }).ToArray();

    private static ConsoleBattleBootstrapper Boot()
    {
        var bootstrapper = new ConsoleBattleBootstrapper(
            BattleStartConfig.CreateDefault(),
            additionalModules: new AbilityKit.Ability.World.DI.IWorldModule[] { new MobaTraceAdapterModule(),
                new MobaGmModule(new AbilityKit.Ability.Host.WorldInputCommandSwitch(true,
                    MobaGmCapabilities.EditActor, MobaGmCapabilities.EditOtherResources, MobaGmCapabilities.Lifecycle,
                    MobaGmCapabilities.Cooldowns)) });
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();
        return bootstrapper;
    }

    /// <summary>按 EnvironmentProfileId 解析环境（常用组→原语）并用 binder 生成环境实体（背景怪/墙等）。返回生成的实体数。</summary>
    private static int BindEnvironment(TestScenario scenario, AbilityKit.Ability.World.DI.IWorldResolver services)
    {
        if (string.IsNullOrEmpty(scenario.EnvironmentProfileId)) return 0;

        var catalog = MobaEnvironmentProfileCatalog.CreateDefault();
        var expander = new MobaEnvironmentGroupExpander();
        if (!catalog.TryResolve(scenario.EnvironmentProfileId, expander, out var resolved)) return 0;

        var binder = new MobaEnvironmentProfileBinder(services);
        var result = binder.Bind(in resolved);
        return result.Handles.Count;
    }

    /// <summary>把场景里声明的障碍物（PlaceObstacleBlock → TestScenario.Obstacles）放进碰撞世界（WorldId 层）。</summary>
    private static void PlaceObstacles(TestScenario scenario, AbilityKit.Ability.World.DI.IWorldResolver services)
    {
        if (scenario.Obstacles == null || scenario.Obstacles.Count == 0) return;
        var binder = new MobaEnvironmentProfileBinder(services);
        foreach (var obstacle in scenario.Obstacles)
        {
            if (obstacle == null) continue;
            binder.PlaceObstacle(new ObstaclePrimitive
            {
                Shape = obstacle.Shape,
                Position = new EnvironmentVector3(obstacle.Position.X, obstacle.Position.Y, obstacle.Position.Z),
                Size = new EnvironmentVector3(obstacle.Size.X, obstacle.Size.Y, obstacle.Size.Z),
            });
        }
    }

    private static void AssembleActors(MobaAcceptanceExpectation expectation, LiveSimSetupActionExecutor executor)
    {
        var actors = expectation.actors ?? Array.Empty<MobaAcceptanceActorExpectation>();
        for (var i = 0; i < actors.Length; i++)
        {
            var actor = actors[i];
            if (actor == null || string.IsNullOrEmpty(actor.alias)) continue;
            // 每个 actor 分配独立 playerId（未显式指定时按序生成），保证 MobaPlayerActorMapService 的输入路由不互相覆盖。
            var playerId = string.IsNullOrEmpty(actor.playerId) ? $"player_{i + 1}" : actor.playerId;
            executor.Execute(new MobaAcceptanceSetupActionExpectation
            {
                action = "spawn_actor",
                alias = actor.alias,
                playerId = playerId,
                teamId = actor.teamId,
                heroId = actor.heroId,
                attributeTemplateId = actor.attributeTemplateId,
                position = actor.spawnPosition,
            });
        }
    }

    private static bool HasAssertions(MobaAcceptanceExpectation expectation) =>
        (expectation.mustContain?.Length ?? 0) > 0 || (expectation.mustNotContain?.Length ?? 0) > 0 ||
        (expectation.stateExpectations?.Length ?? 0) > 0 || (expectation.contextExpectations?.Length ?? 0) > 0 ||
        (expectation.relationships?.Length ?? 0) > 0;

    // —— 完整反向适配：TestScenario + MobaBattleScenarioAssertions → MobaAcceptanceExpectation ——

    private static MobaAcceptanceExpectation ToExpectation(TestScenario scenario)
    {
        var assertions = scenario.Expectations as MobaBattleScenarioAssertions;
        return new MobaAcceptanceExpectation
        {
            caseId = scenario.CaseId,
            actors = scenario.Actors.Select(ToActor).ToArray(),
            setupActions = scenario.Setup.Select(ToSetupAction).ToArray(),
            timeline = scenario.Timeline.Select(ToTimelineStep).ToArray(),
            stateExpectations = assertions?.State.Select(ToState).ToArray() ?? Array.Empty<MobaAcceptanceStateExpectation>(),
            contextExpectations = assertions?.Context.Select(ToContext).ToArray() ?? Array.Empty<MobaAcceptanceContextExpectation>(),
            mustContain = assertions?.MustContain.Select(ToTrace).ToArray() ?? Array.Empty<MobaAcceptanceTraceExpectation>(),
            mustNotContain = assertions?.MustNotContain.Select(ToTrace).ToArray() ?? Array.Empty<MobaAcceptanceTraceExpectation>(),
            relationships = assertions?.Relationships.Select(ToRelationship).ToArray() ?? Array.Empty<MobaAcceptanceRelationshipExpectation>(),
        };
    }

    private static MobaAcceptanceActorExpectation ToActor(TestActor a) => new()
    {
        alias = a.Alias,
        playerId = a.PlayerId,
        teamId = a.TeamId,
        heroId = a.HeroId,
        attributeTemplateId = a.AttributeTemplateId,
        skillIds = a.SkillIds ?? Array.Empty<int>(),
        hasSpawnPosition = a.Position != null,
        spawnPosition = ToVector(a.Position),
        facingDirection = ToVector(a.Facing),
    };

    private static MobaAcceptanceSetupActionExpectation ToSetupAction(TestSetupAction s) => new()
    {
        action = s.Action,
        actorAlias = s.ActorAlias,
        property = s.Property,
        slot = s.Slot,
        level = s.Level,
        value = (float)s.Value,
    };

    private static MobaAcceptanceTimelineStepExpectation ToTimelineStep(TestTimelineStep s) => new()
    {
        atMs = s.AtMs,
        action = s.Action,
        actorAlias = s.ActorAlias,
        targetAlias = s.TargetAlias,
        slot = s.Slot,
        position = ToVector(s.Position),
        direction = ToVector(s.Direction),
        durationMs = s.DurationMs,
    };

    private static MobaAcceptanceTraceExpectation ToTrace(MobaTraceAssertion a) => new()
    {
        kind = a.Kind,
        configId = a.ConfigId,
        minCount = a.MinCount,
        maxCount = a.MaxCount,
        underEffectId = a.UnderEffectId,
    };

    private static MobaAcceptanceStateExpectation ToState(MobaStateAssertion a) => new()
    {
        alias = a.Alias,
        property = a.Property,
        comparator = a.Comparator,
        expectedValue = a.ExpectedValue,
    };

    private static MobaAcceptanceContextExpectation ToContext(MobaContextAssertion a) => new()
    {
        alias = a.Alias,
        kind = a.Kind,
        property = a.Property,
        comparator = a.Comparator,
        expectedValue = a.ExpectedValue,
    };

    private static MobaAcceptanceRelationshipExpectation ToRelationship(MobaRelationshipAssertion a) => new()
    {
        parentKind = a.ParentKind,
        parentConfigId = a.ParentConfigId,
        childKind = a.ChildKind,
        childConfigId = a.ChildConfigId,
    };

    private static MobaAcceptanceVector3Expectation ToVector(TestVector3? v)
        => v is null ? null : new MobaAcceptanceVector3Expectation { x = v.Value.X, y = v.Value.Y, z = v.Value.Z };
}

/// <summary>详细运行结果：中性 verdict + 中性 trace 树 + 富判定摘要。编辑器/CLI 用前两者，webadmin 用 Summary 做回归分析。</summary>
public sealed class MobaBattleScenarioRunOutcome
{
    public BattleScenarioRunResult Result { get; init; } = new BattleScenarioRunResult { Passed = false };
    public BattleScenarioTraceNode[] TraceNodes { get; init; } = Array.Empty<BattleScenarioTraceNode>();
    internal MobaAcceptanceTraceRecord[] TraceRecords { get; init; } = Array.Empty<MobaAcceptanceTraceRecord>();
    public string[] NetworkTrace { get; init; } = Array.Empty<string>();
    public string[] PredictionTrace { get; init; } = Array.Empty<string>();
    public BattleScenarioPredictionRunResult? Prediction { get; init; }
    public string[] PredictionFailures { get; init; } = Array.Empty<string>();
    public string DeterminismFingerprint { get; init; } = string.Empty;

    /// <summary>富判定摘要（verdict/coverage/traceCounts），供 webadmin 回归总结分析；无断言（smoke）时为 null。</summary>
    public MobaAcceptanceSummary? Summary { get; init; }
}

public sealed class MobaBattleScenarioDeterminismResult
{
    public bool Matches { get; init; }
    public MobaBattleScenarioRunOutcome First { get; init; } = new();
    public MobaBattleScenarioRunOutcome Second { get; init; } = new();
}

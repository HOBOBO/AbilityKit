using AbilityKit.Scenario;
using Xunit;

namespace AbilityKit.Scenario.Tests;

/// <summary>
/// 验证中立场景结构、校验规则和项目自定义断言的编解码契约。
/// </summary>
public sealed class ScenarioTests
{
    [Fact]
    public void Scenario_ComposesNeutralStructure()
    {
        var scenario = new TestScenario
        {
            CaseId = "case-1",
            Actors = new[]
            {
                new TestActor { Alias = "caster", HeroId = 1001, Position = new TestVector3(-15, 0, 0) },
                new TestActor { Alias = "target", TeamId = 2, Position = new TestVector3(-12, 0, 0) },
            },
            Timeline = new[]
            {
                new TestTimelineStep { AtMs = 100, Action = "cast_skill", ActorAlias = "caster", TargetAlias = "target" },
            },
        };

        Assert.Empty(TestScenarioValidator.Validate(scenario));
        Assert.Equal(2, scenario.Actors.Count);
        Assert.Equal(-15f, scenario.Actors[0].Position!.Value.X);
    }

    [Fact]
    public void Scenario_ExpectationsIsOpaqueProjectPlugin()
    {
        var expectations = new ProjectExpectations { ExpectedHp = 500 };
        var scenario = new TestScenario { CaseId = "case-2", Expectations = expectations };

        Assert.Same(expectations, scenario.Expectations);
        Assert.Equal(500, ((ProjectExpectations)scenario.Expectations!).ExpectedHp);
    }

    [Fact]
    public void Validator_RejectsMissingCaseId()
    {
        var scenario = new TestScenario();
        Assert.Contains(TestScenarioValidator.Validate(scenario), e => e.Contains("caseId"));
    }

    [Fact]
    public void Codec_RoundTripsNeutralScenario()
    {
        var scenario = new TestScenario
        {
            CaseId = "codec-roundtrip",
            EnvironmentProfileId = "jungle-camp",
            Expectations = new ProjectExpectations { ExpectedHp = 500 },
            Actors = new[]
            {
                new TestActor { Alias = "caster", HeroId = 1001, Position = new TestVector3(-15, 0, 0) },
            },
            Timeline = new[]
            {
                new TestTimelineStep { AtMs = 100, Action = "cast_skill", ActorAlias = "caster" },
            },
        };

        var json = ScenarioCodec.Serialize(scenario);
        var back = ScenarioCodec.Parse(json);

        Assert.Equal("codec-roundtrip", back.CaseId);
        Assert.Equal("jungle-camp", back.EnvironmentProfileId);
        Assert.Equal("caster", back.Actors[0].Alias);
        Assert.Single(back.Timeline);
        Assert.Equal(500, Assert.IsType<ProjectExpectations>(back.Expectations).ExpectedHp);
        Assert.DoesNotContain("\"execution\"", json);
        Assert.DoesNotContain("\"navigationProfileId\"", json);
    }

    [Fact]
    public void Codec_PreservesExplicitNullsForStructuralValidation()
    {
        var scenario = ScenarioCodec.Parse("""
            {
                "caseId": "null-sections",
                "worldProfileId": null,
                "execution": { "endCondition": null },
                "actors": null,
                "obstacles": null,
                "timeline": null,
                "commands": null,
                "setup": null,
                "networkWatches": null,
                "worldParameters": null
            }
            """);

        Assert.Equal(new[]
        {
            "worldProfileId is required",
            "execution.endCondition is required",
            "actors is required",
            "obstacles is required",
            "timeline is required",
            "commands is required",
            "setup is required",
            "networkWatches is required",
            "worldParameters is required",
        }, TestScenarioValidator.Validate(scenario));
    }

    [Theory]
    [InlineData("{\"caseId\":\"legacy\",\"tickRate\":45,\"timeoutMs\":12000}")]
    [InlineData("{\"caseId\":\"legacy\",\"tickRate\":45,\"timeoutMs\":12000,\"execution\":null}")]
    public void Codec_UsesDefaultsForOmittedSectionsAndLegacyExecution(string json)
    {
        var scenario = ScenarioCodec.Parse(json);
        var execution = scenario.ResolveExecution();

        Assert.Empty(TestScenarioValidator.Validate(scenario));
        Assert.Equal("default", scenario.WorldProfileId);
        Assert.Empty(scenario.Actors);
        Assert.Empty(scenario.WorldParameters);
        Assert.Null(scenario.Execution);
        Assert.Equal(45, execution.TickRate);
        Assert.Equal(12_000, execution.MaxDurationMs);
        Assert.Equal(TestEndConditionKinds.TimelineComplete, execution.EndCondition.Kind);
    }

    [Fact]
    public void Codec_RoundTripsExplicitExecutionPolicy()
    {
        var scenario = new TestScenario
        {
            CaseId = "execution-roundtrip",
            Execution = new TestExecutionSpec
            {
                TickRate = 60,
                MaxDurationMs = 5_000,
                SettleDurationMs = 250,
                EndCondition = new TestEndCondition
                {
                    Kind = TestEndConditionKinds.Duration,
                    DurationMs = 4_000,
                },
            },
        };

        var back = ScenarioCodec.Parse(ScenarioCodec.Serialize(scenario));
        var execution = back.ResolveExecution();

        Assert.Equal(60, execution.TickRate);
        Assert.Equal(5_000, execution.MaxDurationMs);
        Assert.Equal(250, execution.SettleDurationMs);
        Assert.Equal(TestEndConditionKinds.Duration, execution.EndCondition.Kind);
        Assert.Equal(4_000, execution.EndCondition.DurationMs);
        Assert.Empty(TestScenarioValidator.Validate(back));
    }

    [Fact]
    public void Validator_RejectsExecutionPastSafetyCeiling()
    {
        var scenario = new TestScenario
        {
            CaseId = "invalid-execution",
            Execution = new TestExecutionSpec
            {
                TickRate = 60,
                MaxDurationMs = 1_000,
                SettleDurationMs = 200,
                EndCondition = new TestEndCondition
                {
                    Kind = TestEndConditionKinds.Duration,
                    DurationMs = 900,
                },
            },
        };

        Assert.Contains(
            TestScenarioValidator.Validate(scenario),
            error => error.Contains("duration plus settleDurationMs", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_ReportsMissingCollectionsWithoutStoppingOtherChecks()
    {
        var scenario = new TestScenario
        {
            CaseId = "missing-collections",
            Actors = null!,
            Obstacles = null!,
            Timeline = null!,
            Commands = null!,
            Setup = null!,
            NetworkWatches = null!,
            WorldParameters = null!,
        };

        string[] expected =
        {
            "actors is required",
            "obstacles is required",
            "timeline is required",
            "commands is required",
            "setup is required",
            "networkWatches is required",
            "worldParameters is required",
        };

        Assert.Equal(expected, TestScenarioValidator.Validate(scenario));
        var error = Assert.Throws<InvalidOperationException>(() => TestScenarioValidator.ThrowIfInvalid(scenario));
        Assert.Equal("Invalid test scenario: " + string.Join("; ", expected), error.Message);
    }

    [Fact]
    public void Validator_ReportsNullJsonEntriesAndContinuesAtOriginalIndices()
    {
        var scenario = ScenarioCodec.Parse("""
            {
                "caseId": "null-entries",
                "actors": [null, { "alias": "caster" }, { "alias": "CASTER" }],
                "obstacles": [null],
                "timeline": [null, { "atMs": -1 }],
                "commands": [null, { "atMs": 30001 }],
                "setup": [{ "action": "project-defined" }, null],
                "networkWatches": [null, { "name": "project-defined" }, null]
            }
            """);

        Assert.Equal(new[]
        {
            "actors[0] is required",
            "duplicate actor alias 'CASTER'",
            "obstacles[0] is required",
            "timeline[0] is required",
            "timeline[1].atMs must be non-negative",
            "commands[0] is required",
            "commands[1].atMs exceeds execution.maxDurationMs",
            "commands[1].name is required",
            "setup[1] is required",
            "networkWatches[0] is required",
            "networkWatches[2] is required",
        }, TestScenarioValidator.Validate(scenario));
    }

    [Fact]
    public void Validator_ReportsNonFiniteSpatialFieldsAtTheirOriginalIndices()
    {
        var scenario = new TestScenario
        {
            CaseId = "non-finite-vectors",
            Actors = new[]
            {
                new TestActor { Alias = "default" },
                new TestActor
                {
                    Alias = "invalid",
                    Position = new TestVector3(float.NaN, 0, 0),
                    Facing = new TestVector3(0, float.PositiveInfinity, 0),
                },
                new TestActor
                {
                    Alias = "finite",
                    Position = new TestVector3(-1, 0, 1),
                    Facing = new TestVector3(0, 0, 0),
                },
            },
            Obstacles = new[]
            {
                new TestObstacle { Id = "flat", Size = new TestVector3(1, 0, 1) },
                new TestObstacle
                {
                    Id = "invalid",
                    Position = new TestVector3(0, 0, float.NegativeInfinity),
                    Size = new TestVector3(float.NaN, 1, 1),
                },
                new TestObstacle { Id = "negative", Size = new TestVector3(1, -1, 1) },
            },
        };

        Assert.Equal(new[]
        {
            "actors[1].position must be finite",
            "actors[1].facing must be finite",
            "obstacles[1].position must be finite",
            "obstacles[1].size must be finite",
            "obstacle 'negative' has invalid size",
        }, TestScenarioValidator.Validate(scenario));
    }

    [Fact]
    public void ResolveExecution_FallsBackToLegacyFieldsOnlyWhenExplicitPolicyIsAbsent()
    {
        var legacy = new TestScenario { TickRate = 45, TimeoutMs = 12_000 }.ResolveExecution();
        var explicitPolicy = new TestExecutionSpec { TickRate = 60, MaxDurationMs = 10_000 };
        var scenario = new TestScenario { TickRate = 45, TimeoutMs = 12_000, Execution = explicitPolicy };

        Assert.Equal(45, legacy.TickRate);
        Assert.Equal(12_000, legacy.MaxDurationMs);
        Assert.Equal(500, legacy.SettleDurationMs);
        Assert.Equal(TestEndConditionKinds.TimelineComplete, legacy.EndCondition.Kind);
        Assert.Same(explicitPolicy, scenario.ResolveExecution());
    }

    private sealed class ProjectExpectations
    {
        public int ExpectedHp { get; init; }
    }
}

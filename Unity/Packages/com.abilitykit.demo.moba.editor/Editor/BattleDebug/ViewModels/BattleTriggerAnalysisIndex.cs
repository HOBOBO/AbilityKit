using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Share.Config;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 发布配置的引用索引与归档内观测统计；两者独立，不推断历史订阅。
    /// </summary>
    internal sealed class BattleTriggerAnalysisIndex
    {
        private readonly Dictionary<int, List<string>> _references = new();
        private readonly Dictionary<int, Evidence> _evidence = new();

        internal IReadOnlyDictionary<int, Evidence> Observed => _evidence;
        internal IEnumerable<int> ReferencedIds => _references.Keys;
        internal void ClearReferences() => _references.Clear();
        internal IReadOnlyList<string> References(int triggerId) => _references.TryGetValue(triggerId, out var paths)
            ? paths : (IReadOnlyList<string>)Array.Empty<string>();

        internal void LoadReferences(MobaConfigDatabase config)
        {
            _references.Clear();
            foreach (var skill in All<SkillMO>(config))
            {
                if (config.TryGetSkillFlow(skill.PreCastFlowId, out var preCast))
                    AddPhases(preCast.Phases, $"技能 #{skill.Id} / 前摇 Flow #{preCast.Id}");
                if (config.TryGetSkillFlow(skill.CastFlowId, out var cast))
                    AddPhases(cast.Phases, $"技能 #{skill.Id} / 施放 Flow #{cast.Id}");
            }

            foreach (var passive in All<PassiveSkillMO>(config)) Add(passive.TriggerIds, $"被动 #{passive.Id} / 绑定");
            foreach (var buff in All<BuffMO>(config))
            {
                Add(buff.TriggerIds, $"Buff #{buff.Id} / 绑定");
                Add(buff.OnAddEffects, $"Buff #{buff.Id} / 添加");
                Add(buff.OnRemoveEffects, $"Buff #{buff.Id} / 移除");
                Add(buff.OnIntervalEffects, $"Buff #{buff.Id} / 间隔");
            }
            foreach (var process in All<ContinuousProcessMO>(config))
            {
                Add(process.TriggerIds, $"Continuous #{process.Id} / 绑定");
                Add(process.IntervalTriggerIds, $"Continuous #{process.Id} / 间隔");
            }
            foreach (var gameplay in All<GameplayMO>(config)) Add(gameplay.TriggerIds, $"玩法 #{gameplay.Id} / 绑定");
            foreach (var projectile in All<ProjectileMO>(config))
            {
                var label = $"投射物 #{projectile.Id}";
                Add(projectile.OnSpawnTriggerIds, label + " / 生成");
                Add(projectile.OnHitTriggerIds, label + " / 命中");
                Add(projectile.OnHitEffectId, label + " / 命中效果");
                Add(projectile.OnTickTriggerIds, label + " / Tick");
                Add(projectile.OnArrivalTriggerIds, label + " / 到达");
                Add(projectile.OnExitTriggerIds, label + " / 退场");
            }
            foreach (var area in All<AoeMO>(config))
            {
                var label = $"区域 #{area.Id}";
                Add(area.OnDelayTriggerIds, label + " / 延迟");
                Add(area.OnEnterTriggerIds, label + " / 进入");
                Add(area.OnExitTriggerIds, label + " / 离开");
                Add(area.OnCrossTriggerIds, label + " / 穿越");
                Add(area.OnIntervalTriggerIds, label + " / 间隔");
            }
        }

        private void AddPhases(IReadOnlyList<SkillPhaseDTO> phases, string path)
        {
            if (phases == null) return;
            for (var index = 0; index < phases.Count; index++) AddPhase(phases[index], $"{path} / 阶段[{index}]");
        }

        private void AddPhase(SkillPhaseDTO phase, string path)
        {
            if (phase == null) return;
            if (!string.IsNullOrWhiteSpace(phase.PhaseId)) path += $" {phase.PhaseId}";
            Add(phase.RulePlan?.TriggerIds, path + " / RulePlan");
            if (phase.Timeline?.Events != null)
                foreach (var item in phase.Timeline.Events)
                    if (item != null) Add(item.EffectId, $"{path} / Timeline {item.AtMs}ms");
            Add(phase.Window?.OpenTriggerIds, path + " / 窗口开启");
            Add(phase.Window?.TickTriggerIds, path + " / 窗口 Tick");
            Add(phase.Window?.CloseTriggerIds, path + " / 窗口关闭");
            AddPhases(phase.Children, path);
            AddPhase(phase.Repeat?.Phase, path + " / 重复");
        }

        private static IEnumerable<T> All<T>(MobaConfigDatabase config) where T : class =>
            config.GetTable<T>()?.All() ?? Array.Empty<T>();

        private void Add(IReadOnlyList<int> ids, string path)
        {
            if (ids == null) return;
            foreach (var id in ids) Add(id, path);
        }

        private void Add(int id, string path)
        {
            if (id <= 0) return;
            if (!_references.TryGetValue(id, out var paths)) _references.Add(id, paths = new List<string>());
            if (!paths.Contains(path)) paths.Add(path);
        }

        internal void ClearEvidence() => _evidence.Clear();

        internal void AddCase(MobaScenarioRunIndex.Case runCase, IReadOnlyList<BattleDiagnosticEvent> events)
        {
            var cases = new Dictionary<int, CaseEvidence>();
            foreach (var item in events)
            {
                int id;
                BattleDiagnosticTriggerAnalysisStage stage;
                BattleDiagnosticTriggerAnalysisResult result;
                var count = 1;
                var isRaw = item.Payload.TryGetTriggerAnalysis(out var raw);
                if (isRaw) (id, stage, result) = (raw.TriggerId, raw.Stage, raw.Result);
                else if (item.Payload.TryGetTriggerAnalysisAggregate(out var aggregate))
                    (id, stage, result, count) = (aggregate.TriggerId, aggregate.Stage, aggregate.Result, aggregate.OccurrenceCount);
                else continue;
                if (id <= 0 || count <= 0) continue;
                if (!_evidence.TryGetValue(id, out var evidence)) _evidence.Add(id, evidence = new Evidence());
                if (!cases.TryGetValue(id, out var sample))
                {
                    cases.Add(id, sample = new CaseEvidence(runCase));
                    evidence.Cases.Add(sample);
                }
                var issue = result == BattleDiagnosticTriggerAnalysisResult.Failed || result == BattleDiagnosticTriggerAnalysisResult.Blocked;
                evidence.RecordCount++;
                evidence.ObservedCount += count;
                if (issue)
                {
                    evidence.Issues.TryGetValue((stage, result), out var previous);
                    evidence.Issues[(stage, result)] = previous + count;
                }

                if (sample.Event.Sequence == 0 || (isRaw && !sample.IsRaw) ||
                    (isRaw == sample.IsRaw && ((issue && !sample.IsIssue) ||
                        (issue == sample.IsIssue && item.Sequence > sample.Event.Sequence))))
                {
                    sample.Event = item;
                    sample.IsRaw = isRaw;
                    sample.IsIssue = issue;
                }
            }
        }

        internal sealed class Evidence
        {
            internal int RecordCount;
            internal long ObservedCount;
            internal readonly List<CaseEvidence> Cases = new();
            internal readonly Dictionary<(BattleDiagnosticTriggerAnalysisStage, BattleDiagnosticTriggerAnalysisResult), long> Issues = new();
        }

        internal sealed class CaseEvidence
        {
            internal CaseEvidence(MobaScenarioRunIndex.Case runCase) => Case = runCase;
            internal MobaScenarioRunIndex.Case Case { get; }
            internal BattleDiagnosticEvent Event;
            internal bool IsRaw;
            internal bool IsIssue;
        }
    }
}

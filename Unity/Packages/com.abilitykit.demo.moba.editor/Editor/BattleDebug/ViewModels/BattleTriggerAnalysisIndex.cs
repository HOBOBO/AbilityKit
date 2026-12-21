using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan.Json;
using static AbilityKit.Demo.Moba.Config.Core.MobaConfigPaths;
using EntryKind = AbilityKit.Demo.Moba.Services.MobaTriggerEntryKind;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 发布配置的引用索引与归档内观测统计；两者独立，不推断历史订阅。
    /// </summary>
    internal sealed class BattleTriggerAnalysisIndex
    {
        private readonly Dictionary<int, List<Location>> _references = new();
        private readonly Dictionary<int, Evidence> _evidence = new();
        private static readonly Lazy<MobaEventSubscriptionRegistry> EventTypes = new(() => new MobaEventSubscriptionRegistry());

        private static (string Label, Func<string, string> UnavailableField) DescribeEntryContract(EntryKind entry) => entry switch
        {
            EntryKind.ProjectileHit => ("投射物命中直调（Global）", null),
            EntryKind.ProjectileLifecycle => ("投射物生成／到达／周期直调（Global）",
                field => field == MobaBattlePayloadFields.ProjectileExitReason ? "退场原因只在投射物退场直调中可读。" : null),
            EntryKind.ProjectileExit => ("投射物退场直调（Global）", null),
            EntryKind.AreaStage => ("区域阶段直调（Global）",
                field => field is MobaBattlePayloadFields.AreaResidenceMs or MobaBattlePayloadFields.AreaResidenceRatio
                    ? "区域阶段直调没有停留采样；施法区域结算是另一条调用路径。" : null),
            EntryKind.BuffStage => ("Buff 阶段直调（Global）", null),
            EntryKind.PassiveSubscription => ("被动事件订阅（OwnerBound）", null),
            EntryKind.SkillRulePlan => ("技能 RulePlan 门禁（Global）", null),
            EntryKind.SkillTimeline => ("技能 Timeline 效果直调（Global，解包效果上下文）", null),
            EntryKind.SkillWindow => ("技能 Window 回调（Global）", null),
            _ => ("入口未核对", null)
        };

        internal static Type ResolvePayloadType(EntryKind entry, TriggerPlanJsonDatabase.Record record)
        {
            if (entry == EntryKind.PassiveSubscription && record.TriggerId > 0 && record.Scope == TriggerPlanScope.OwnerBound &&
                record.EventId != 0 && !string.IsNullOrEmpty(record.EventName) &&
                EventTypes.Value.TryGetArgsType(record.EventName, out var payloadType)) return payloadType;
            return MobaTableTriggerReferenceCatalog.ResolveDirectPayloadType(entry);
        }

        internal static string UnavailableAtStage(EntryKind entry, string field) => DescribeEntryContract(entry).UnavailableField?.Invoke(field);

        internal static string DescribeEntry(EntryKind entry, TriggerPlanJsonDatabase.Record record)
        {
            var label = DescribeEntryContract(entry).Label;
            var payloadType = ResolvePayloadType(entry, record);
            return payloadType == null
                ? $"{label} · 载荷类型未知"
                : $"{label} · 载荷类型 {payloadType.Name}（不代表所有字段可读）";
        }

        internal IReadOnlyDictionary<int, Evidence> Observed => _evidence;
        internal IEnumerable<int> ReferencedIds => _references.Keys;
        internal void ClearReferences() => _references.Clear();
        internal IReadOnlyList<Location> References(int triggerId) => _references.TryGetValue(triggerId, out var locations)
            ? locations : (IReadOnlyList<Location>)Array.Empty<Location>();

        internal void LoadReferences(MobaConfigDatabase config)
        {
            _references.Clear();
            foreach (var skill in All<SkillMO>(config))
            {
                if (config.TryGetSkillFlow(skill.PreCastFlowId, out var preCast))
                    AddPhases(preCast.Phases, new Location(SkillFlowsFile, preCast.Id, $"技能 #{skill.Id} / 前摇 Flow #{preCast.Id}", "Phases"));
                if (config.TryGetSkillFlow(skill.CastFlowId, out var cast))
                    AddPhases(cast.Phases, new Location(SkillFlowsFile, cast.Id, $"技能 #{skill.Id} / 施放 Flow #{cast.Id}", "Phases"));
            }

            MobaTableTriggerReferences.VisitPublished(config, Add);
        }

        private void AddPhases(IReadOnlyList<SkillPhaseDTO> phases, Location parent, bool consumed = true)
        {
            if (phases == null) return;
            for (var index = 0; index < phases.Count; index++)
                AddPhase(phases[index], parent.Field($"{parent.FieldPath}[{index}]"), consumed);
        }

        private void AddPhase(SkillPhaseDTO phase, Location row, bool consumed)
        {
            if (phase == null) return;
            var path = row.FieldPath;
            var kind = consumed ? (SkillPhaseType)phase.Type : default;
            foreach (var field in MobaSkillFlowTriggerReferences.ReadPhase(phase, includeInactive: true))
            {
                var location = row.Field(path + "." + field.Path(camelCase: false), phase.PhaseId,
                    field.TimelineEvent?.AtMs, consumed ? field.Entry : EntryKind.Unknown);
                if (field.TimelineEvent is { } item) Add(item.EffectId, location);
                else Add(field.Ids, location);
            }
            AddPhases(phase.Children, row.Field(path + "." + nameof(SkillPhaseDTO.Children)), MobaSkillFlowTriggerReferences.UsesChildList(kind));
            AddPhase(phase.Repeat?.Phase, row.Field(path + "." + nameof(SkillPhaseDTO.Repeat) + "." + nameof(SkillRepeatPhaseDTO.Phase)), kind == SkillPhaseType.Repeat);
        }

        private static IEnumerable<T> All<T>(MobaConfigDatabase config) where T : class =>
            config.GetTable<T>()?.All() ?? Array.Empty<T>();

        private void Add(IReadOnlyList<int> ids, Location location)
        {
            if (ids == null) return;
            foreach (var id in ids) Add(id, location);
        }

        private void Add(int id, Location location)
        {
            if (id <= 0) return;
            if (!_references.TryGetValue(id, out var locations)) _references.Add(id, locations = new List<Location>());
            if (!locations.Contains(location)) locations.Add(location);
        }

        /// <summary>
        /// 发布表的行和字段路径；时间轴打点另保留阶段 ID 与毫秒值。
        /// </summary>
        internal readonly struct Location
        {
            internal readonly string Table;
            internal readonly int RowId;
            internal readonly string FieldPath;
            internal readonly string PhaseId;
            internal readonly int? AtMs;
            internal readonly EntryKind Entry;
            private readonly string _caller;

            internal Location(string table, int rowId, string caller, string fieldPath = null, string phaseId = null, int? atMs = null,
                EntryKind entry = EntryKind.Unknown)
            {
                Table = table;
                RowId = rowId;
                _caller = caller;
                FieldPath = fieldPath;
                PhaseId = phaseId;
                AtMs = atMs;
                Entry = entry == EntryKind.Unknown ? MobaTableTriggerReferences.Entry(table, fieldPath) : entry;
            }

            internal Location Field(string path, string phaseId = null, int? atMs = null, EntryKind entry = EntryKind.Unknown) =>
                new(Table, RowId, _caller, path, phaseId, atMs, entry);
            internal string Label => $"{_caller} / " + (string.IsNullOrEmpty(PhaseId) ? "" : PhaseId + " / ") + FieldPath +
                (AtMs.HasValue ? $" ({AtMs}ms)" : string.Empty);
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

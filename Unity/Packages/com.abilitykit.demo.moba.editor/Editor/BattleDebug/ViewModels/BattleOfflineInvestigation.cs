using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 将已留存的事实整理为可检索的排查线索，不判定用例，也不推测未采集的因果。
    /// </summary>
    internal sealed class BattleOfflineInvestigation
    {
        internal enum Filter { Focus, Attention, Impact, Cast, All }

        internal sealed class Clue
        {
            internal BattleDiagnosticEvent? Event { get; }
            internal BattleDiagnosticTraceNodeSummary? Node { get; }
            internal Filter Category { get; }
            internal bool IsKey { get; }
            internal int Frame { get; }
            internal long RootId { get; }
            internal long LinkedContextId { get; }
            internal string Title { get; }
            internal string Source { get; }
            internal string Target { get; }
            internal string Route => string.IsNullOrEmpty(Target) ? Source : $"{Source} → {Target}";
            internal string Detail { get; }
            internal string Object { get; }
            internal string Identity => Event.HasValue ? $"事件 #{Event.Value.Sequence}" : $"Trace 节点 #{Node.Value.ContextId}";
            internal string FrameLabel => BattleDiagnosticFrames.IsValid(Frame) ? $"F{Frame}" : "未记录帧";
            internal string RawSummary => Event?.Summary ?? Node?.EndReason ?? string.Empty;
            internal string Technical { get; }

            internal Clue(BattleDiagnosticEvent? item, BattleDiagnosticTraceNodeSummary? node, Filter category, bool isKey,
                int frame, long rootId, long linkedContextId, string title, string source, string target, string detail, string subject)
            {
                Event = item;
                Node = node;
                Category = category;
                IsKey = isKey;
                Frame = frame;
                RootId = rootId;
                LinkedContextId = linkedContextId;
                Title = title;
                Source = source;
                Target = target;
                Detail = detail;
                Object = subject;
                var fields = new List<string>();
                AddReference(fields, "来源", item?.SourceActor ?? node.Value.SourceObject);
                AddReference(fields, "目标", item?.TargetActor ?? node.Value.TargetObject);
                if (item.HasValue)
                {
                    var evidence = item.Value;
                    AddReference(fields, "对象", evidence.SubjectObject);
                    if (evidence.ConfigId != 0) fields.Add($"配置 {evidence.DefinitionKind} {evidence.ConfigId}");
                    if (evidence.Payload.TryGetSkillFailure(out var failure)) fields.Add($"失败标记：{failure.Stage} / {failure.Code}");
                }
                else if (node.Value.Definition.HasDefinitionId)
                    fields.Add($"配置 {node.Value.Definition.Kind} {node.Value.Definition.DefinitionId}");
                if (rootId > 0) fields.Add($"Trace 根链 #{rootId}");
                var contextId = item?.ContextId ?? node.Value.ContextId;
                if (contextId > 0) fields.Add($"Trace 节点 #{contextId}");
                Technical = string.Join("\n", fields);
            }

            internal bool IsIn(Filter filter) => filter == Filter.All || (filter == Filter.Focus ? IsKey : Category == filter);

            internal bool Matches(string[] terms) => terms.All(term =>
                Contains(Title, term) || Contains(Source, term) || Contains(Target, term) || Contains(Detail, term) ||
                Contains(Object, term) || Contains(FrameLabel, term) || Contains(Identity, term) ||
                Contains(Technical, term) || Contains(RawSummary, term));

            private static bool Contains(string value, string term) => value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;

            private static void AddReference(List<string> fields, string role, BattleDiagnosticRuntimeObjectReference reference)
            {
                if (reference.HasRuntimeId)
                    fields.Add($"{role}：{BattleDebugDisplayText.RuntimeObjectKind(reference.Kind)} #{reference.RuntimeId}" +
                        (reference.IsResolved ? $":{reference.Generation}" : "（引用未记录代次）"));
            }
        }

        private readonly Dictionary<long, List<Clue>> _byRoot = new Dictionary<long, List<Clue>>();
        private readonly Clue[] _clues;
        internal IReadOnlyList<BattleDiagnosticTraceRootSummary> Roots { get; }
        internal string[] RootChoices { get; }
        internal int EventCount { get; }
        internal int ObjectCount { get; }
        internal int AttentionCount { get; }
        internal int ImpactCount { get; }
        internal long EvictedEvents { get; }
        internal long RejectedEvents { get; }
        internal Filter InitialFilter { get; }

        internal BattleOfflineInvestigation(BattleDiagnosticSessionSnapshot snapshot, BattleDiagnosticOfflineSession session)
        {
            var events = snapshot.Events.Events;
            var nodes = snapshot.Trace.Nodes;
            var definitions = snapshot.Definitions.Items.ToDictionary(item => item.Reference);
            var names = new ParticipantNames(snapshot, session, definitions);
            Roots = BattleDiagnosticTraceRootProjection.Project(nodes)
                .OrderBy(root => SortFrame(root.Root.StartFrame)).ThenBy(root => root.RootContextId).ToArray();
            var rootContexts = Roots.ToDictionary(root => root.RootContextId, root => root.Root.ContextId);
            var traceContexts = nodes.ToLookup(node => (node.RootContextId, node.ContextId));
            var rootLabels = Roots.Select(root =>
            {
                var node = root.Root;
                var actor = names.Caption(node.Scope, node.SourceObject, node.StartFrame);
                var frame = BattleDiagnosticFrames.IsValid(node.StartFrame) ? $"F{node.StartFrame}" : "未记录帧";
                return $"{frame} · {actor} · {Describe(BattleDebugDisplayText.TraceKind(node.Kind), node.Definition, definitions)}";
            }).ToArray();
            var duplicateRoots = rootLabels.GroupBy(label => label).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            RootChoices = new[] { "全场（含未关联 Trace 的记录）" }.Concat(rootLabels.Select((label, index) =>
                duplicateRoots.Contains(label) ? $"{label} · #{Roots[index].RootContextId}" : label)).ToArray();

            EventCount = events.Count;
            ObjectCount = snapshot.Objects.Items.Count;
            EvictedEvents = snapshot.Events.Metrics.EvictedCount;
            RejectedEvents = snapshot.Events.Metrics.RejectedCount;
            var clues = new List<Clue>(events.Count + Roots.Count);
            foreach (var item in events)
            {
                var category = Classify(in item);
                var linked = rootContexts.TryGetValue(item.RootContextId, out var rootContext)
                    ? traceContexts.Contains((item.RootContextId, item.ContextId)) ? item.ContextId : rootContext
                    : 0;
                var definition = item.ConfigId != 0
                    ? new BattleDiagnosticDefinitionReference(item.DefinitionKind, item.ConfigId) : default;
                var subject = names.Caption(item.Scope, item.SubjectObject, item.Frame, out var namedSubject);
                var eventTitle = EventTitle(in item);
                var title = namedSubject && ResolveName(definition, definitions) == null
                    ? $"{eventTitle} · {subject}" : Describe(eventTitle, definition, definitions);
                clues.Add(new Clue(item, null, category, IsKeyEvent(in item, category), item.Frame, item.RootContextId, linked,
                    title,
                    names.Caption(item.Scope, item.SourceActor, item.Frame),
                    item.TargetActor.HasRuntimeId ? names.Caption(item.Scope, item.TargetActor, item.Frame) : string.Empty,
                    Explain(in item), item.SubjectObject.HasRuntimeId ? subject : string.Empty));
            }
            foreach (var node in nodes)
            {
                var isIssue = node.State == BattleDiagnosticTraceNodeState.Failed || node.State == BattleDiagnosticTraceNodeState.ForceEnded;
                if (!isIssue && !string.Equals(node.Kind, "SkillCast", StringComparison.Ordinal)) continue;
                var category = isIssue ? Filter.Attention : Filter.Cast;
                var frame = isIssue && BattleDiagnosticFrames.IsValid(node.EndFrame) ? node.EndFrame : node.StartFrame;
                var outcome = isIssue ? node.State == BattleDiagnosticTraceNodeState.Failed ? "节点失败" : "节点被强制结束" :
                    BattleDiagnosticFrames.IsValid(node.EndFrame) ? $"记录结束于 {node.EndFrame} 帧" : "未记录结束帧";
                clues.Add(new Clue(null, node, category, true, frame, node.RootContextId, node.ContextId,
                    Describe(BattleDebugDisplayText.TraceKind(node.Kind), node.Definition, definitions),
                    names.Caption(node.Scope, node.SourceObject, node.StartFrame),
                    node.TargetObject.HasRuntimeId ? names.Caption(node.Scope, node.TargetObject, node.StartFrame) : string.Empty,
                    outcome, string.Empty));
            }
            _clues = clues.OrderBy(item => SortFrame(item.Frame)).ThenBy(item => item.Event.HasValue ? 0 : 1)
                .ThenBy(item => item.Event?.Sequence ?? item.Node.Value.ContextId).ToArray();
            AttentionCount = _clues.Count(item => item.Category == Filter.Attention);
            ImpactCount = _clues.Count(item => item.Category == Filter.Impact);
            InitialFilter = _clues.Any(item => item.IsKey) ? Filter.Focus : Filter.All;
            foreach (var item in _clues)
            {
                if (item.RootId <= 0) continue;
                if (!_byRoot.TryGetValue(item.RootId, out var list)) _byRoot.Add(item.RootId, list = new List<Clue>());
                list.Add(item);
            }
        }

        internal Clue[] Find(long rootId, Filter filter, string search)
        {
            IReadOnlyList<Clue> source = rootId == 0 ? _clues :
                _byRoot.TryGetValue(rootId, out var root) ? (IReadOnlyList<Clue>)root : Array.Empty<Clue>();
            var terms = search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return source.Where(item => item.IsIn(filter) && item.Matches(terms)).ToArray();
        }

        private static int SortFrame(int frame) => BattleDiagnosticFrames.IsValid(frame) ? frame : int.MaxValue;

        private static Filter Classify(in BattleDiagnosticEvent item)
        {
            if (item.Outcome == BattleDiagnosticEventOutcome.Failed || item.Outcome == BattleDiagnosticEventOutcome.Cancelled ||
                item.Outcome == BattleDiagnosticEventOutcome.Interrupted || item.Kind == BattleDiagnosticEventKind.SkillFailure ||
                item.Kind == BattleDiagnosticEventKind.Warning || item.Kind == BattleDiagnosticEventKind.Exception)
                return Filter.Attention;
            if (item.Payload.TryGetBuffLifecycle(out var buff) && buff.Stage == BattleDiagnosticBuffLifecycleStage.Interval)
                return Filter.All;
            switch (item.Kind)
            {
                case BattleDiagnosticEventKind.Damage:
                case BattleDiagnosticEventKind.Heal:
                case BattleDiagnosticEventKind.BuffAdded:
                case BattleDiagnosticEventKind.BuffRemoved:
                case BattleDiagnosticEventKind.ProjectileHit:
                case BattleDiagnosticEventKind.SummonSpawned:
                    return Filter.Impact;
                case BattleDiagnosticEventKind.SkillRuntimeStarted:
                case BattleDiagnosticEventKind.SkillRuntimeEnded:
                case BattleDiagnosticEventKind.SkillEconomy:
                case BattleDiagnosticEventKind.InputCommand:
                    return Filter.Cast;
                default:
                    return Filter.All;
            }
        }

        private static bool IsKeyEvent(in BattleDiagnosticEvent item, Filter category)
        {
            if (category == Filter.Attention || category == Filter.Impact) return true;
            if (item.Kind != BattleDiagnosticEventKind.SkillRuntimeStarted && item.Kind != BattleDiagnosticEventKind.SkillRuntimeEnded)
                return false;
            return !item.Payload.TryGetSkillExecution(out var skill) ||
                skill.Stage == BattleDiagnosticSkillExecutionStage.CastStarted || skill.Stage == BattleDiagnosticSkillExecutionStage.CastCompleted;
        }

        private static string EventTitle(in BattleDiagnosticEvent item)
        {
            if (item.Payload.TryGetSkillExecution(out var skill) && Enum.IsDefined(typeof(BattleDiagnosticSkillExecutionStage), skill.Stage))
                return BattleDebugDisplayText.SkillExecutionStage(skill.Stage);
            if (item.Payload.TryGetBuffLifecycle(out var buff))
            {
                switch (buff.Stage)
                {
                    case BattleDiagnosticBuffLifecycleStage.Applied: return "Buff 生效";
                    case BattleDiagnosticBuffLifecycleStage.Refreshed: return "Buff 刷新";
                    case BattleDiagnosticBuffLifecycleStage.StackChanged: return "Buff 层数变化";
                    case BattleDiagnosticBuffLifecycleStage.Interval: return "Buff 周期触发";
                    case BattleDiagnosticBuffLifecycleStage.Removed: return "Buff 移除";
                }
            }
            return BattleDebugDisplayText.EventKind(item.Kind);
        }

        private static string Describe(string kind, BattleDiagnosticDefinitionReference reference,
            IReadOnlyDictionary<BattleDiagnosticDefinitionReference, BattleDiagnosticDefinition> definitions)
        {
            if (!reference.HasDefinitionId) return kind;
            var name = ResolveName(reference, definitions);
            return $"{kind} · {(name ?? $"配置 {reference.DefinitionId}")}";
        }

        private static string ResolveName(BattleDiagnosticDefinitionReference reference,
            IReadOnlyDictionary<BattleDiagnosticDefinitionReference, BattleDiagnosticDefinition> definitions) =>
            definitions.TryGetValue(reference, out var definition) && definition.IsResolved &&
                !string.IsNullOrWhiteSpace(definition.DisplayName) ? definition.DisplayName.Trim() : null;

        private static string Explain(in BattleDiagnosticEvent item)
        {
            if (item.Payload.TryGetDamageCalculation(out var damage))
            {
                switch (damage.Stage)
                {
                    case BattleDiagnosticDamageStage.Completed:
                        var hp = BattleDiagnosticDamageCalculationPayload.ToDisplayValue(damage.AppliedHpDamageRaw);
                        var shield = BattleDiagnosticDamageCalculationPayload.ToDisplayValue(damage.ShieldAbsorbRaw);
                        return $"实际扣血 {hp:0.##}" + (shield > 0 ? $" · 护盾吸收 {shield:0.##}" : string.Empty);
                    case BattleDiagnosticDamageStage.TargetMissing: return "未找到伤害目标";
                    case BattleDiagnosticDamageStage.ShieldCommitRejected: return "护盾变更未获提交";
                    case BattleDiagnosticDamageStage.HealthCommitRejected: return "生命值变更未获提交";
                    case BattleDiagnosticDamageStage.InvalidRequest: return "伤害请求无效";
                    case BattleDiagnosticDamageStage.TransactionRejected: return "伤害事务未获提交";
                    case BattleDiagnosticDamageStage.ExecutionFailed: return "伤害执行异常";
                    case BattleDiagnosticDamageStage.PostCommitNotificationFailed: return "伤害已提交，后续通知失败";
                }
            }
            if (item.Payload.TryGetSkillFailure(out var failure))
                return string.IsNullOrWhiteSpace(failure.Message) ? "未记录失败原因" : failure.Message;
            if (item.Payload.TryGetSkillExecution(out var skill) && skill.EndReason > 0 &&
                Enum.IsDefined(typeof(MobaSkillRuntimeEndReason), skill.EndReason))
                return $"结束原因：{BattleDebugDisplayText.SkillRuntimeEndReason((MobaSkillRuntimeEndReason)skill.EndReason)}";
            if (item.Outcome == BattleDiagnosticEventOutcome.Succeeded)
            {
                if (item.Payload.TryGetBuffLifecycle(out var buff))
                {
                    switch (buff.Stage)
                    {
                        case BattleDiagnosticBuffLifecycleStage.Applied: return buff.StackCount > 0 ? $"已生效 · {buff.StackCount} 层" : "已生效";
                        case BattleDiagnosticBuffLifecycleStage.Refreshed: return "已刷新持续时间";
                        case BattleDiagnosticBuffLifecycleStage.StackChanged: return $"{buff.PreviousStackCount} 层 → {buff.StackCount} 层";
                        case BattleDiagnosticBuffLifecycleStage.Removed: return "已移除";
                    }
                }
                switch (item.Kind)
                {
                    case BattleDiagnosticEventKind.ProjectileHit: return "已命中 · 伤害另见结算记录";
                    case BattleDiagnosticEventKind.Damage: return "记录为成功 · 无结构化扣血值";
                    case BattleDiagnosticEventKind.Heal: return "记录为成功 · 无结构化回复值";
                    default: return string.Empty;
                }
            }
            return item.Outcome == BattleDiagnosticEventOutcome.None ? string.Empty : BattleDebugDisplayText.EventOutcome(item.Outcome);
        }

        /// <summary>
        /// 只用当前档案里的同帧状态或生命周期关系命名；名字冲突时保留实例标识。
        /// </summary>
        private sealed class ParticipantNames
        {
            private readonly BattleDiagnosticOfflineSession _session;
            private readonly IReadOnlyDictionary<BattleDiagnosticDefinitionReference, BattleDiagnosticDefinition> _definitions;
            private readonly Dictionary<string, BattleDiagnosticRuntimeObjectReference> _firstIdentity =
                new Dictionary<string, BattleDiagnosticRuntimeObjectReference>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _sharedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            internal ParticipantNames(BattleDiagnosticSessionSnapshot snapshot, BattleDiagnosticOfflineSession session,
                IReadOnlyDictionary<BattleDiagnosticDefinitionReference, BattleDiagnosticDefinition> definitions)
            {
                _session = session;
                _definitions = definitions;
                if (snapshot.Objects.Scope == session.SessionInfo.Scope)
                    foreach (var entry in snapshot.Objects.Items)
                        Register(ObjectName(entry), entry.Reference);
                foreach (var actor in snapshot.State.Actors)
                    if (actor.Scope == session.SessionInfo.Scope)
                        Register(ActorName(actor), ActorReference(actor));
            }

            internal string Caption(BattleDiagnosticSessionScope scope, BattleDiagnosticRuntimeObjectReference reference, int frame) =>
                Caption(scope, reference, frame, out _);

            internal string Caption(BattleDiagnosticSessionScope scope, BattleDiagnosticRuntimeObjectReference reference, int frame, out bool named)
            {
                named = false;
                if (!reference.HasRuntimeId) return "未记录来源";
                var relation = _session.ResolveRelation(scope, in reference, frame);
                var kind = BattleDebugDisplayText.RuntimeObjectKind(reference.Kind);
                if (relation.IsAmbiguous) return $"{kind} #{reference.RuntimeId}（代次不明）";
                if (relation.ActorSnapshot is BattleDiagnosticActorSummary actor)
                {
                    var actorKind = BattleDebugDisplayText.ActorKind(actor.Kind);
                    var matched = ActorReference(actor);
                    if (matched.Generation == 0 && relation.CatalogEntry is BattleDiagnosticRuntimeObject catalog)
                        matched = catalog.Reference;
                    var name = ActorName(actor) ?? (relation.CatalogEntry is BattleDiagnosticRuntimeObject entry ? ObjectName(entry) : null);
                    named = name != null;
                    return Format(name, actorKind, actor.ConfigId, matched);
                }
                if (relation.CatalogEntry is BattleDiagnosticRuntimeObject item)
                {
                    var name = ObjectName(item);
                    named = name != null;
                    return Format(name, ObjectKind(item), item.DefinitionId, item.Reference);
                }
                return $"{kind} #{reference.RuntimeId}（仅引用）";
            }

            private void Register(string name, BattleDiagnosticRuntimeObjectReference reference)
            {
                if (name == null) return;
                if (!_firstIdentity.TryGetValue(name, out var first)) _firstIdentity.Add(name, reference);
                else if (first.Kind != reference.Kind || first.RuntimeId != reference.RuntimeId ||
                    (first.IsResolved && reference.IsResolved && first.Generation != reference.Generation))
                    _sharedNames.Add(name);
                else if (!first.IsResolved && reference.IsResolved) _firstIdentity[name] = reference;
            }

            private string Format(string name, string kind, int configId, BattleDiagnosticRuntimeObjectReference reference)
            {
                if (name != null && !_sharedNames.Contains(name)) return name;
                var caption = name ?? (configId != 0 ? $"{kind} 配置 {configId}" : kind);
                var generation = reference.IsResolved ? $":{reference.Generation}" : string.Empty;
                return $"{caption} #{reference.RuntimeId}{generation}";
            }

            private static string ObjectKind(BattleDiagnosticRuntimeObject item) => item.ActorKind != BattleDiagnosticActorKind.Unknown
                ? BattleDebugDisplayText.ActorKind(item.ActorKind) : BattleDebugDisplayText.RuntimeObjectKind(item.Kind);

            private string ObjectName(BattleDiagnosticRuntimeObject item) => Name(ObjectKind(item), item.DisplayName,
                item.DefinitionKind, item.DefinitionId);

            private string ActorName(BattleDiagnosticActorSummary actor) => Name(BattleDebugDisplayText.ActorKind(actor.Kind),
                actor.DisplayName, BattleDiagnosticDefinitionKind.Actor, actor.ConfigId);

            private string Name(string kind, string displayName, BattleDiagnosticDefinitionKind definitionKind, int configId)
            {
                var name = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : configId == 0 ? null :
                    ResolveName(new BattleDiagnosticDefinitionReference(definitionKind, configId), _definitions);
                return name == null ? null : $"{name}（{kind}）";
            }

            private static BattleDiagnosticRuntimeObjectReference ActorReference(BattleDiagnosticActorSummary actor) =>
                BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, actor.ActorId, actor.Generation);
        }
    }

    /// <summary>
    /// 管理单场排查的筛选、选中项和分页；切换布局不会改变证据选择。
    /// </summary>
    internal sealed class BattleOfflineInvestigationBrowseState
    {
        internal const int PageSize = 24;
        private readonly int[] _counts = new int[(int)BattleOfflineInvestigation.Filter.All + 1];
        private BattleOfflineInvestigation.Clue[] _matches = Array.Empty<BattleOfflineInvestigation.Clue>();
        internal BattleOfflineInvestigation Model { get; private set; }
        internal BattleOfflineInvestigation.Filter Filter { get; private set; }
        internal string Query { get; private set; } = string.Empty;
        internal int RootIndex { get; private set; }
        internal IReadOnlyList<BattleOfflineInvestigation.Clue> Visible { get; private set; } = Array.Empty<BattleOfflineInvestigation.Clue>();
        internal int SelectedIndex { get; private set; } = -1;
        internal int Page { get; private set; }
        internal int PageCount => Math.Max(1, (Visible.Count + PageSize - 1) / PageSize);
        internal BattleOfflineInvestigation.Clue Selected => SelectedIndex < 0 ? null : Visible[SelectedIndex];

        internal int Count(BattleOfflineInvestigation.Filter filter) => _counts[(int)filter];

        internal void Reset(BattleOfflineInvestigation model)
        {
            Model = model;
            Filter = model?.InitialFilter ?? BattleOfflineInvestigation.Filter.All;
            RootIndex = Page = 0;
            Query = string.Empty;
            SelectedIndex = -1;
            Visible = Array.Empty<BattleOfflineInvestigation.Clue>();
            RefreshMatches();
        }

        internal void SetCriteria(int rootIndex, string query, BattleOfflineInvestigation.Filter filter)
        {
            var needsQuery = RootIndex != rootIndex || Query != query;
            if (!needsQuery && Filter == filter) return;
            RootIndex = rootIndex;
            Query = query;
            Filter = filter;
            if (needsQuery) RefreshMatches();
            else ApplyFilter();
        }

        internal bool Select(int index)
        {
            if (index < 0 || index >= Visible.Count || index == SelectedIndex) return false;
            SelectedIndex = index;
            Page = index / PageSize;
            return true;
        }

        internal bool ChangePage(int page) => page >= 0 && page < PageCount && page != Page && Select(page * PageSize);

        private void RefreshMatches()
        {
            var rootId = RootIndex > 0 ? Model.Roots[RootIndex - 1].RootContextId : 0;
            _matches = Model?.Find(rootId, BattleOfflineInvestigation.Filter.All, Query) ?? Array.Empty<BattleOfflineInvestigation.Clue>();
            Array.Clear(_counts, 0, _counts.Length);
            foreach (var clue in _matches)
            {
                if (clue.Category != BattleOfflineInvestigation.Filter.All) _counts[(int)clue.Category]++;
                if (clue.IsKey) _counts[(int)BattleOfflineInvestigation.Filter.Focus]++;
            }
            _counts[(int)BattleOfflineInvestigation.Filter.All] = _matches.Length;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var previous = Selected;
            var visible = Filter == BattleOfflineInvestigation.Filter.All ? _matches : _matches.Where(clue => clue.IsIn(Filter)).ToArray();
            Visible = visible;
            SelectedIndex = visible.Length == 0 ? -1 : Math.Max(0, Array.IndexOf(visible, previous));
            Page = SelectedIndex < 0 ? 0 : SelectedIndex / PageSize;
        }
    }
}

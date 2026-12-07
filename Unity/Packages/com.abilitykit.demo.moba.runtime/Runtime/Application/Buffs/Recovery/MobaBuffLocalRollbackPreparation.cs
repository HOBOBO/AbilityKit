using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Services.Buffs.Core;
using AbilityKit.Demo.Moba.Services.Buffs.Presentation;
using AbilityKit.Demo.Moba.Services.Buffs.Tagging;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Protocol.Moba.StateSync;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Services.Buffs
{
    // Local rollback metadata; deliberately separate from the network Buff recovery DTO.
    internal sealed class MobaBuffLocalRollbackEntry
    {
        [JsonProperty(Required = Required.Always)] public int TargetActorId;
        [JsonProperty(Required = Required.Always)] public int BuffId;
        [JsonProperty(Required = Required.Always)] public int SourceActorId;
        [JsonProperty(Required = Required.Always)] public long SourceContextId;
        [JsonProperty(Required = Required.Always)] public long RetainId;
        [JsonProperty(Required = Required.Always)] public MobaBuffContextSourceCheckpoint ContextSource;
        [JsonProperty(Required = Required.Always)] public bool HasContinuous;
        [JsonProperty(Required = Required.Always)] public int ModifierSourceId;
        [JsonProperty(Required = Required.AllowNull)] public long? DurationRaw;
        [JsonProperty(Required = Required.Always)] public long ElapsedRaw;
        [JsonProperty(Required = Required.Always)] public long IntervalRemainingRaw;
        [JsonProperty(Required = Required.Always)] public int State;
        [JsonProperty(Required = Required.AllowNull)] public string Configuration;
    }

    // Explicit local DTO: do not rely on JSON assigning readonly runtime structs.
    internal sealed class MobaBuffContextSourceCheckpoint
    {
        [JsonProperty(Required = Required.Always)] public int ResolveKind, Boundary, ContextKind, ExecutionKind;
        [JsonProperty(Required = Required.Always)] public int SourceActorId, TargetActorId, ConfigId, TriggerId, Frame, RuntimeConfigId;
        [JsonProperty(Required = Required.Always)] public long SourceContextId, ParentContextId, RootContextId, OwnerContextId;
        [JsonProperty(Required = Required.AllowNull)] public string RuntimeKind;
        [JsonProperty(Required = Required.Always)] public bool HasLiveRuntime;
        [JsonProperty(Required = Required.Always)] public long SkillRuntimeId, SkillRootContextId;
        [JsonProperty(Required = Required.Always)] public int SkillGeneration;

        public static MobaBuffContextSourceCheckpoint Capture(in MobaContextSourceView value) => new MobaBuffContextSourceCheckpoint
        {
            ResolveKind = (int)value.ResolveKind, Boundary = (int)value.Boundary,
            ContextKind = (int)value.ContextKind, ExecutionKind = (int)value.ExecutionKind,
            SourceActorId = value.SourceActorId, TargetActorId = value.TargetActorId,
            ConfigId = value.ConfigId, TriggerId = value.TriggerId, Frame = value.Frame,
            RuntimeConfigId = value.RuntimeConfigId, SourceContextId = value.SourceContextId,
            ParentContextId = value.ParentContextId, RootContextId = value.RootContextId,
            OwnerContextId = value.OwnerContextId, RuntimeKind = value.RuntimeKind,
            HasLiveRuntime = value.HasLiveRuntime, SkillRuntimeId = value.SkillRuntimeHandle.RuntimeId,
            SkillRootContextId = value.SkillRuntimeHandle.RootContextId, SkillGeneration = value.SkillRuntimeHandle.Generation,
        };

        public MobaContextSourceView ToView() => new MobaContextSourceView(
            (MobaContextSourceResolveKind)ResolveKind, (MobaContextSourceBoundary)Boundary,
            (EffectContextKind)ContextKind, (MobaExecutionKind)ExecutionKind,
            SourceActorId, TargetActorId, SourceContextId, ParentContextId, RootContextId, OwnerContextId,
            ConfigId, TriggerId, Frame, RuntimeKind, RuntimeConfigId, HasLiveRuntime,
            new MobaSkillCastRuntimeHandle(SkillRuntimeId, SkillGeneration, SkillRootContextId));
    }

    public sealed partial class MobaBuffStateRecoveryProvider
    {
        internal void ValidateLocalLifecycleOwnership()
        {
            if (!(_continuous is DefaultContinuousManager manager))
                throw new InvalidOperationException("Local Buff rollback requires explicit Continuous registration ownership.");
            var registered = new HashSet<IContinuous>(manager.GetAllContinuous());
            var owned = new HashSet<IContinuous>();
            foreach (var actor in _actors.Entries)
            {
                if (actor.Value == null || !actor.Value.hasBuffs || actor.Value.buffs.Active == null) continue;
                foreach (var runtime in actor.Value.buffs.Active)
                {
                    if (runtime == null) continue;
                    _runtimeContexts.ValidateBuffContextOwnership(runtime);
                    var continuous = runtime.Continuous;
                    if (continuous == null || continuous.IsTerminated) continue;
                    if (!registered.Contains(continuous) || !owned.Add(continuous) ||
                        !ReferenceEquals(continuous.Runtime, runtime) || continuous.BuffId != runtime.BuffId ||
                        continuous.SourceActorId != runtime.SourceId || continuous.TargetActorId != actor.Key ||
                        continuous.SourceContextId != runtime.SourceContextId)
                        throw new InvalidOperationException("Live Buff and Continuous ownership is inconsistent.");
                }
            }
            foreach (var continuous in registered)
                if (continuous is BuffContinuousRuntime && !owned.Contains(continuous))
                    throw new InvalidOperationException("Registered Buff Continuous has no repository owner.");
        }

        internal MobaBuffLocalRollbackEntry[] CaptureLocalRollbackEntries()
        {
            var entries = new List<MobaBuffLocalRollbackEntry>();
            foreach (var pair in _actors.Entries)
            {
                if (pair.Value == null || !pair.Value.hasBuffs || pair.Value.buffs.Active == null) continue;
                foreach (var runtime in pair.Value.buffs.Active)
                {
                    if (runtime == null || runtime.BuffId <= 0) continue;
                    var continuous = runtime.Continuous;
                    var hasContinuous = continuous != null && !continuous.IsTerminated;
                    entries.Add(new MobaBuffLocalRollbackEntry
                    {
                        TargetActorId = pair.Key, BuffId = runtime.BuffId,
                        SourceActorId = runtime.SourceId, SourceContextId = runtime.SourceContextId,
                        RetainId = runtime.SkillRuntimeRetainHandle.IsValid ? runtime.SkillRuntimeRetainHandle.RetainId : 0,
                        ContextSource = MobaBuffContextSourceCheckpoint.Capture(runtime.ContextSource), HasContinuous = hasContinuous,
                        ModifierSourceId = hasContinuous ? continuous.ModifierSourceId : 0,
                        DurationRaw = hasContinuous ? continuous.DurationRaw : null,
                        ElapsedRaw = hasContinuous ? continuous.ElapsedRaw : 0,
                        IntervalRemainingRaw = hasContinuous ? continuous.IntervalRemainingRaw : 0,
                        State = hasContinuous ? (int)continuous.State : 0,
                        Configuration = hasContinuous ? CaptureLocalBuffConfiguration(runtime.BuffId) : null,
                    });
                }
            }
            entries.Sort((a, b) => CompareEntries(ToIdentity(a), ToIdentity(b)));
            return entries.ToArray();
        }

        internal IReadOnlyList<BuffContinuousRuntime> PrepareLocalRollback(byte[] state,
            MobaBuffLocalRollbackEntry[] metadata, in MobaSkillRuntimeRollbackPayload targetSkills,
            IReadOnlyDictionary<long, MobaExecutionContextNode> executionNodes, ISet<long> contextIds) =>
            PrepareLocalBuffs(acceptParent => ParseAndValidate(state, acceptParent), metadata, targetSkills.Retains, executionNodes, contextIds);

        private IReadOnlyList<BuffContinuousRuntime> PrepareLocalBuffs(
            Func<Func<MobaBuffStateRecoveryEntry, bool>, MobaBuffStateRecoveryEntry[]> readEntries,
            MobaBuffLocalRollbackEntry[] metadata, MobaSkillRuntimeRetainRollbackEntry[] retains,
            IReadOnlyDictionary<long, MobaExecutionContextNode> executionNodes, ISet<long> contextIds)
        {
            if (metadata == null) throw new InvalidOperationException("Local Buff metadata is missing.");
            var byIdentity = new Dictionary<(int, int, int, long), MobaBuffLocalRollbackEntry>();
            foreach (var entry in metadata)
                if (entry == null || !byIdentity.TryAdd((entry.TargetActorId, entry.BuffId, entry.SourceActorId, entry.SourceContextId), entry))
                    throw new InvalidOperationException("Duplicate or invalid local Buff metadata.");
            var targetRetains = new Dictionary<long, MobaSkillRuntimeRetainRollbackEntry>();
            foreach (var retain in retains ?? Array.Empty<MobaSkillRuntimeRetainRollbackEntry>())
                if (!targetRetains.TryAdd(retain.RetainId, retain))
                    throw new InvalidOperationException("Duplicate target skill retain.");
            var usedRetains = new HashSet<long>();
            var entries = readEntries(entry =>
            {
                if (!byIdentity.TryGetValue((entry.TargetActorId, entry.BuffId, entry.SourceActorId, entry.SourceContextId), out var local))
                    return false;
                // An unretained handle is provenance, not ownership of the Buff lifetime.
                if (local.RetainId == 0) return true;
                return targetRetains.TryGetValue(local.RetainId, out var retain) &&
                    retain.RuntimeId == entry.SkillRuntimeId && retain.Generation == entry.SkillRuntimeGeneration &&
                    retain.RootContextId == entry.SkillRuntimeRootContextId &&
                    retain.ChildKind == (int)MobaSkillRuntimeChildKind.Buff && retain.ChildId == entry.SourceContextId &&
                    retain.ChildContextId == entry.SourceContextId && retain.ChildConfigId == entry.BuffId;
            });
            if (entries.Length != metadata.Length) throw new InvalidOperationException("Local Buff metadata membership differs from Buff state.");
            var staged = new List<BuffContinuousRuntime>();
            var sourceIds = new HashSet<int>();
            foreach (var entry in entries)
            {
                if (!byIdentity.TryGetValue((entry.TargetActorId, entry.BuffId, entry.SourceActorId, entry.SourceContextId), out var local) ||
                    local.RetainId < 0 || local.ContextSource == null || local.HasContinuous != entry.HasContinuous ||
                    local.RetainId != 0 && (!entry.SkillRuntimeHandle.IsValid || !usedRetains.Add(local.RetainId)) ||
                    entry.RuntimeContextId != 0 && !contextIds.Contains(entry.RuntimeContextId) ||
                    entry.StackCount < 1 || float.IsNaN(entry.RemainingSeconds) || entry.RemainingSeconds < 0 ||
                    float.IsNaN(entry.IntervalRemainingSeconds) || float.IsInfinity(entry.IntervalRemainingSeconds))
                    throw new InvalidOperationException("Local Buff state, retain, or context identity is invalid.");
                if (MobaExecutionContextRegistry.IsExecutionContextId(entry.SourceContextId) &&
                    (!executionNodes.TryGetValue(entry.SourceContextId, out var sourceNode) ||
                     sourceNode.Kind != MobaExecutionKind.BuffApply || sourceNode.ConfigId != entry.BuffId ||
                     sourceNode.SourceActorId != entry.SourceActorId || sourceNode.TargetActorId != entry.TargetActorId))
                    throw new InvalidOperationException("Local Buff source execution context is missing or mismatched.");
                ValidateLocalContextSource(local.ContextSource, entry);
                if (!entry.HasContinuous)
                {
                    if (local.ModifierSourceId != 0 || local.DurationRaw.HasValue || local.ElapsedRaw != 0 ||
                        local.IntervalRemainingRaw != 0 || local.State != 0 || local.Configuration != null)
                        throw new InvalidOperationException("Absent Buff Continuous has unexpected local state.");
                    continue;
                }
                if (local.ElapsedRaw < 0 || local.IntervalRemainingRaw == long.MinValue ||
                    local.DurationRaw.HasValue && (local.DurationRaw.Value <= 0 || local.DurationRaw.Value < local.ElapsedRaw) ||
                    local.State != (int)ContinuousState.Active && local.State != (int)ContinuousState.Paused ||
                    !string.Equals(local.Configuration, CaptureLocalBuffConfiguration(entry.BuffId), StringComparison.Ordinal))
                    throw new InvalidOperationException("Local Buff Continuous timing, state, or configuration is invalid.");
                _configs.TryGetBuff(entry.BuffId, out var config);
                if (local.IntervalRemainingRaw < 0 &&
                    (config.IntervalMs <= 0 || config.OnIntervalEffects == null || config.OnIntervalEffects.Count == 0))
                    throw new InvalidOperationException("Non-periodic Buff Continuous cannot contain interval backlog.");
                var hasModifiers = config.Modifiers != null && config.Modifiers.Count > 0;
                if (hasModifiers != (local.ModifierSourceId > 0) || local.ModifierSourceId < 0 ||
                    local.ModifierSourceId > 0 && !sourceIds.Add(local.ModifierSourceId))
                    throw new InvalidOperationException("Invalid local Buff modifier source identity.");
                // This object remains isolated. No activation, registration, context or ID allocation.
                var remaining = local.DurationRaw.HasValue
                    ? Deterministic.Fixed64.FromRaw(local.DurationRaw.Value - local.ElapsedRaw).ToSingle()
                    : float.PositiveInfinity;
                if (!remaining.Equals(entry.RemainingSeconds) ||
                    !Deterministic.Fixed64.FromRaw(local.IntervalRemainingRaw).ToSingle().Equals(entry.IntervalRemainingSeconds))
                    throw new InvalidOperationException("Local Buff fixed timing differs from its state views.");
                var planned = new BuffContinuousRuntime(config, entry.SourceActorId, entry.TargetActorId,
                    entry.RemainingSeconds, BuffTagLifecycle.ResolveRequirements(config, _tagTemplates));
                planned.BindSourceContext(entry.SourceContextId);
                if (local.ModifierSourceId > 0) planned.AssignModifierSourceId(local.ModifierSourceId);
                var runtime = new Components.BuffRuntime();
                entry.ApplyTo(runtime);
                runtime.ContextSource = local.ContextSource.ToView();
                runtime.Continuous = planned;
                runtime.TagRequirements = planned.TagRequirements;
                planned.BindRuntime(runtime);
                planned.RefreshRaw(entry.SourceActorId, local.DurationRaw, entry.StackCount, config.MaxStacks, planned.TagRequirements);
                planned.RestoreLocalDuration(local.DurationRaw);
                planned.RestoreLocalLifecycle((ContinuousState)local.State, local.ElapsedRaw, local.IntervalRemainingRaw);
                staged.Add(planned);
            }
            foreach (var retain in targetRetains.Values)
                if (retain.ChildKind == (int)MobaSkillRuntimeChildKind.Buff && !usedRetains.Contains(retain.RetainId))
                    throw new InvalidOperationException("Target Buff retain has no matching Buff metadata.");
            return staged.AsReadOnly();
        }

        /// <summary>
        /// 封存固定名单中没有额外玩法效果的计时 Buff，按需验证完整的 HUD 活动域。
        /// 仅复制领域值，不交付帧同步检查点或运行时对象。
        /// </summary>
        internal TimedBuffCut CaptureTimedBuffCut(MobaPresentationCueSnapshotService hud = null, bool captureEmpty = false)
        {
            ValidateLocalLifecycleOwnership();
            var entries = CaptureEntries();
            var active = hud?.ActiveCues.Values.Where(item => item.Entry.Domain == (int)PresentationCueDomain.Buff)
                .ToDictionary(item => item.Key, StringComparer.Ordinal);
            if (entries.Length == 0)
            {
                if ((active?.Count ?? 0) != 0 || _skillRuntimes.CaptureRollbackSnapshot().Retains.Any(retain => retain.Child.Kind == MobaSkillRuntimeChildKind.Buff))
                    throw new InvalidOperationException("本地计时 Buff 截面含有无归属的表现或施法保留引用。");
                if (_runtimeContexts.Registry.GetRollbackEntityIds().Length != 0)
                    throw new InvalidOperationException("空 Buff 域含有未覆盖的运行时上下文。");
                if (!captureEmpty) return null;
                return new TimedBuffCut(entries, Array.Empty<MobaBuffLocalRollbackEntry>(), Array.Empty<long>(),
                    _runtimeContexts.Registry.NextEntityId) { _hud = Array.Empty<(MobaPresentationCueSnapshotEntry, int, int)>() };
            }
            var metadata = CaptureLocalRollbackEntries();
            foreach (var state in entries)
            {
                if (!state.HasContinuous || !_actors.Contains(state.SourceActorId))
                    throw new InvalidOperationException($"本地计时 Buff {state.BuffId} 含有未覆盖的依赖。");
                ValidateFiniteTimedConfiguration(state.BuffId, hud != null);
            }
            if (metadata.Any(entry => !entry.DurationRaw.HasValue || entry.State != (int)ContinuousState.Active))
                throw new InvalidOperationException("本地计时 Buff 不覆盖无限期或暂停的实例。");

            var registry = _runtimeContexts.Registry;
            var contextIds = registry.GetRollbackEntityIds();
            if (!contextIds.SequenceEqual(entries.Where(entry => entry.RuntimeContextId != 0)
                    .Select(entry => entry.RuntimeContextId).OrderBy(id => id)) ||
                contextIds.Any(id => id <= 0 || id >= registry.NextEntityId))
                throw new InvalidOperationException("本地计时 Buff 截面不覆盖其他运行时上下文实体。");
            var cut = new TimedBuffCut(entries, metadata, contextIds, registry.NextEntityId);
            var prepared = cut.Prepare(this);
            if (active != null) cut.CaptureHud(this, prepared, active);
            return cut;
        }

        /// <summary>
        /// 本地类型化 Buff 记录，按正式仓库顺序恢复；持续对象注册顺序由提交方恢复。
        /// </summary>
        internal sealed partial class TimedBuffCut
        {
            private readonly MobaBuffStateRecoveryEntry[] _entries;
            private readonly MobaBuffLocalRollbackEntry[] _metadata;
            private readonly long[] _contextIds;
            private readonly long _nextContext;
            internal (MobaPresentationCueSnapshotEntry Entry, int SourceVersion, int TargetVersion)[] _hud;

            /// <summary>
            /// 已验证完整的权威 Buff 活动域，空域也须与未捕获区分。
            /// </summary>
            internal bool IncludesHud => _hud != null || _hudIdentities != null;

            /// <summary>
            /// 有限网络恢复只允许完整空域，不能仅凭没有持续对象丢弃计时 Buff 元数据。
            /// </summary>
            internal bool IsEmpty => _entries.Length == 0 && _metadata.Length == 0 && _contextIds.Length == 0 &&
                (_hud == null || _hud.Length == 0);

            internal TimedBuffCut(MobaBuffStateRecoveryEntry[] entries, MobaBuffLocalRollbackEntry[] metadata,
                long[] contextIds, long nextContext)
            {
                _entries = entries;
                _metadata = metadata;
                _contextIds = contextIds;
                _nextContext = nextContext;
            }

            internal IReadOnlyList<BuffContinuousRuntime> Restore(MobaBuffStateRecoveryProvider provider, int tick,
                MobaPresentationCueSnapshotService hud = null)
            {
                if (provider.CaptureEntries().Length != 0 || provider._runtimeContexts.Registry.GetRollbackEntityIds().Length != 0)
                    throw new InvalidOperationException("候选的 Buff 仓库或运行时上下文非空。");
                var ordered = Prepare(provider);
                if (IncludesHud)
                {
                    if (hud == null) throw new InvalidOperationException("候选缺少 Buff 表现服务。");
                    var incoming = ResolveHud(provider, ordered).ToDictionary(item => item.Entry.InstanceKey, StringComparer.Ordinal);
                    var restored = new List<(MobaPresentationCueSnapshotEntry, Func<(float, float)>)>(incoming.Count);
                    foreach (var (buff, expected) in DescribeHud(provider, ordered))
                    {
                        if (!incoming.Remove(expected.InstanceKey, out var item) || !MatchesHud(in item.Entry, in expected) ||
                            !item.Entry.RemainingSeconds.Equals(expected.RemainingSeconds) || !item.Entry.ElapsedSeconds.Equals(expected.ElapsedSeconds) ||
                            !provider._actors.MatchesEntityVersion(buff.SourceActorId, item.SourceVersion) ||
                            !provider._actors.MatchesEntityVersion(buff.TargetActorId, item.TargetVersion))
                            throw new InvalidOperationException("候选计时 Buff 与权威 HUD 提示不匹配。");
                        restored.Add((expected, () => (buff.ElapsedSeconds, buff.RemainingSeconds)));
                    }
                    if (incoming.Count != 0) throw new InvalidOperationException("候选缺少 HUD 提示所属的计时 Buff。");
                    hud.RestoreLocalBuffActiveSet(restored);
                }
                var repository = new BuffRepository();
                foreach (var buff in ordered)
                {
                    provider._actors.TryGet(buff.TargetActorId, out var actor);
                    var list = repository.GetOrCreateList(actor);
                    list.Add(buff.Runtime);
                    BuffRepository.MarkDirty(list);
                }
                provider._runtimeContexts.RestoreLocalBuffBindings(_nextContext, _contextIds,
                    ordered.Select(buff => (buff.Runtime, buff.TargetActorId)).ToArray(), tick);
                return ordered;
            }

            /// <summary>
            /// 用同一提交的正式活动提示证明归属；计时从已封存的 Buff 值读取，而非历史开始提示。
            /// </summary>
            internal void CaptureHud(MobaBuffStateRecoveryProvider provider, BuffContinuousRuntime[] ordered,
                Dictionary<string, MobaActivePresentationCue> active)
            {
                var captured = new List<(MobaPresentationCueSnapshotEntry, int, int)>(active.Count);
                foreach (var (buff, expected) in DescribeHud(provider, ordered))
                {
                    if (!active.Remove(expected.InstanceKey, out var present) || !MatchesHud(present.Entry, in expected))
                        throw new InvalidOperationException("权威计时 Buff 缺少一致的 HUD 活动提示。");
                    captured.Add((expected, provider._actors.GetEntityVersion(buff.SourceActorId),
                        provider._actors.GetEntityVersion(buff.TargetActorId)));
                }
                if (active.Count != 0) throw new InvalidOperationException("权威 Buff 表现域含有未覆盖的活动提示。");
                _hud = captured.ToArray();
            }

            private static IEnumerable<(BuffContinuousRuntime Buff, MobaPresentationCueSnapshotEntry Expected)> DescribeHud(
                MobaBuffStateRecoveryProvider provider, BuffContinuousRuntime[] ordered)
            {
                var reporter = new MobaBuffPresentationCueReporter(provider._configs, null);
                foreach (var buff in ordered)
                {
                    if (!provider._configs.TryGetBuff(buff.BuffId, out var config))
                        throw new InvalidOperationException("计时 Buff 缺少正式配置。");
                    if (config.PresentationTemplateId == 0) continue;
                    if (!reporter.TryDescribeTimedHud(config, buff, out var cue) || !(cue.RemainingSeconds > 0f))
                        throw new InvalidOperationException("计时 Buff 模板不属于受支持的 HUD 表现。");
                    yield return (buff, cue);
                }
            }

            private static bool MatchesHud(in MobaPresentationCueSnapshotEntry cue, in MobaPresentationCueSnapshotEntry expected) =>
                cue.Domain == expected.Domain && cue.OwnerKind == expected.OwnerKind && cue.CueKind == expected.CueKind &&
                cue.Lifetime == expected.Lifetime && cue.InstanceKey == expected.InstanceKey && cue.RequestKey == expected.RequestKey &&
                cue.InstanceId == expected.InstanceId && cue.SourceActorId == expected.SourceActorId && cue.TargetActorId == expected.TargetActorId &&
                cue.SourceContextId == expected.SourceContextId && cue.RootContextId == expected.RootContextId &&
                cue.OwnerContextId == expected.OwnerContextId && cue.OriginKind == expected.OriginKind &&
                cue.ContextKind == expected.ContextKind && cue.SourceConfigId == expected.SourceConfigId &&
                cue.ContextEventId == expected.ContextEventId && cue.TemplateId == expected.TemplateId && cue.VfxId == expected.VfxId &&
                (PresentationCueSemantics.Classify(cue.Stage) is PresentationCueTransition.Start or PresentationCueTransition.KeepActive) &&
                cue.SfxId == 0 && cue.StackCount == expected.StackCount && cue.MaxStackCount == expected.MaxStackCount &&
                cue.Targets?.Length == 1 && cue.Targets[0] == expected.TargetActorId &&
                !(cue.Positions?.Length > 0 || cue.Parameters?.Length > 0 || cue.NumericParamKeys?.Length > 0 || cue.StringParamKeys?.Length > 0) &&
                cue.OffsetX.Equals(expected.OffsetX) && cue.OffsetY.Equals(expected.OffsetY) && cue.OffsetZ.Equals(expected.OffsetZ) &&
                cue.DurationMsOverride == expected.DurationMsOverride && cue.Scale.Equals(expected.Scale) &&
                cue.ColorR.Equals(expected.ColorR) && cue.ColorG.Equals(expected.ColorG) &&
                cue.ColorB.Equals(expected.ColorB) && cue.ColorA.Equals(expected.ColorA);

            internal BuffContinuousRuntime[] Prepare(MobaBuffStateRecoveryProvider provider)
            {
                var snapshot = provider._skillRuntimes.CaptureRollbackSnapshot();
                var nodes = provider._skillRuntimes.ExecutionContextRegistry.CaptureLifecycleSnapshot();
                var prepared = PrepareValues(provider, in snapshot, nodes);
                foreach (var local in _metadata)
                {
                    if (local.RetainId == 0) continue;
                    var buff = prepared.Single(buff => buff.TargetActorId == local.TargetActorId && buff.BuffId == local.BuffId &&
                        buff.SourceActorId == local.SourceActorId && buff.SourceContextId == local.SourceContextId);
                    var child = new MobaSkillRuntimeChildRef(MobaSkillRuntimeChildKind.Buff, buff.SourceContextId,
                        buff.SourceContextId, buff.BuffId);
                    if (!provider._skillRuntimes.TryFindRetain(buff.Runtime.SkillRuntimeHandle, in child, out var retain) ||
                        retain.RetainId != local.RetainId)
                        throw new InvalidOperationException("本地计时 Buff 缺少精确的施法保留引用。");
                    buff.Runtime.SkillRuntimeRetainHandle = retain;
                }
                return prepared;
            }

            internal BuffContinuousRuntime[] PrepareValues(MobaBuffStateRecoveryProvider provider,
                in MobaSkillCastRuntimeServiceSnapshot snapshot, IReadOnlyList<MobaExecutionContextNode> nodes)
            {
                var retains = snapshot.Retains
                    .Where(retain => retain.Child.Kind == MobaSkillRuntimeChildKind.Buff)
                    .Select(retain => new MobaSkillRuntimeRetainRollbackEntry(retain.RetainId, retain.Runtime.RuntimeId,
                        retain.Runtime.Generation, retain.Runtime.RootContextId, (int)retain.Child.Kind, retain.Child.ChildId,
                        retain.Child.ContextId, retain.Child.ConfigId)).ToArray();
                var prepared = provider.PrepareLocalBuffs(acceptParent =>
                    provider.ValidateEntries((MobaBuffStateRecoveryEntry[])_entries.Clone(), acceptParent),
                    ResolveMetadata(provider), retains, nodes.ToDictionary(node => node.ContextId), new HashSet<long>(_contextIds));
                var byIdentity = prepared.ToDictionary(buff => (buff.TargetActorId, buff.BuffId, buff.SourceActorId, buff.SourceContextId));
                return _entries.Select(entry => byIdentity[(entry.TargetActorId, entry.BuffId, entry.SourceActorId, entry.SourceContextId)]).ToArray();
            }
        }

        private static void ValidateLocalContextSource(MobaBuffContextSourceCheckpoint source, in MobaBuffStateRecoveryEntry entry)
        {
            var view = source.ToView();
            if (!Enum.IsDefined(typeof(MobaContextSourceResolveKind), view.ResolveKind) ||
                !Enum.IsDefined(typeof(MobaContextSourceBoundary), view.Boundary) ||
                !Enum.IsDefined(typeof(EffectContextKind), view.ContextKind) ||
                source.ExecutionKind < 0 || source.ExecutionKind > byte.MaxValue ||
                !Enum.IsDefined(typeof(MobaExecutionKind), view.ExecutionKind) || source.Frame < 0 ||
                view.IsValid && (view.SourceActorId != entry.SourceActorId || view.TargetActorId != entry.TargetActorId ||
                    view.SourceContextId != entry.SourceContextId || view.ConfigId != entry.BuffId ||
                    !view.SkillRuntimeHandle.Equals(entry.SkillRuntimeHandle)))
                throw new InvalidOperationException(
                    $"Local Buff context source differs from its state identity. buff={entry.BuffId}, " +
                    $"actor={view.SourceActorId}/{entry.SourceActorId}, target={view.TargetActorId}/{entry.TargetActorId}, " +
                    $"context={view.SourceContextId}/{entry.SourceContextId}, config={view.ConfigId}/{entry.BuffId}, " +
                    $"skill={view.SkillRuntimeHandle.RuntimeId}:{view.SkillRuntimeHandle.Generation}:{view.SkillRuntimeHandle.RootContextId}/" +
                    $"{entry.SkillRuntimeHandle.RuntimeId}:{entry.SkillRuntimeHandle.Generation}:{entry.SkillRuntimeHandle.RootContextId}");
        }

        private string CaptureLocalBuffConfiguration(int buffId)
        {
            if (_configs == null || !_configs.TryGetBuff(buffId, out var buff) || buff == null)
                throw new InvalidOperationException($"Local Buff configuration is missing: {buffId}.");
            return JsonConvert.SerializeObject(buff);
        }

        private static MobaBuffStateRecoveryEntry ToIdentity(MobaBuffLocalRollbackEntry value) =>
            new MobaBuffStateRecoveryEntry(value.TargetActorId, value.BuffId, 0, 0, value.SourceActorId, 0,
                value.SourceContextId, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }
}

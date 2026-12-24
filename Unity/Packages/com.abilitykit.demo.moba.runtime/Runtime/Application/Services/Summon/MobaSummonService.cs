using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Util.Converter;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Effect;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Services.Observability;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.Cue;
using AbilityKit.Demo.Moba.Triggering;
using StableStringId = AbilityKit.Triggering.Eventing.StableStringId;

namespace AbilityKit.Demo.Moba.Services
{
    public readonly struct MobaSummonInputIdentity : IEquatable<MobaSummonInputIdentity>
    {
        public MobaSummonInputIdentity(int actorId, int entityVersion, long inputSequence, int frame)
        { ActorId = actorId; EntityVersion = entityVersion; InputSequence = inputSequence; Frame = frame; }
        public int ActorId { get; }
        public int EntityVersion { get; }
        public long InputSequence { get; }
        public int Frame { get; }
        public bool IsValid => ActorId > 0 && EntityVersion > 0 && InputSequence > 0 && Frame >= 0;
        public bool Equals(MobaSummonInputIdentity other) => ActorId == other.ActorId && EntityVersion == other.EntityVersion && InputSequence == other.InputSequence && Frame == other.Frame;
        public override bool Equals(object obj) => obj is MobaSummonInputIdentity other && Equals(other);
        public override int GetHashCode() { unchecked { var h = ActorId; h = h * 397 ^ EntityVersion; h = h * 397 ^ InputSequence.GetHashCode(); return h * 397 ^ Frame; } }
    }

    public readonly struct MobaSummonRequestTicket
    {
        internal MobaSummonRequestTicket(MobaSummonInputIdentity identity, int ordinal)
        { Identity = identity; Ordinal = ordinal; }
        public MobaSummonInputIdentity Identity { get; }
        public int Ordinal { get; }
        public bool IsValid => Identity.IsValid && Ordinal > 0;
    }

    internal sealed class MobaSummonRollbackState
    {
        public MobaSummonRollbackState(MobaSummonRollbackEntry[] entries, MobaSummonRequestResult[] requests,
            KeyValuePair<MobaSummonInputIdentity, int>[] nextOrdinals)
        { Entries = entries; Requests = requests; NextOrdinals = nextOrdinals; }
        public MobaSummonRollbackEntry[] Entries { get; }
        public MobaSummonRequestResult[] Requests { get; }
        public KeyValuePair<MobaSummonInputIdentity, int>[] NextOrdinals { get; }
    }

    internal readonly struct MobaSummonRequestKey : IEquatable<MobaSummonRequestKey>
    {
        public MobaSummonRequestKey(MobaSummonInputIdentity identity, int ordinal)
        { ActorId = identity.ActorId; EntityVersion = identity.EntityVersion; InputSequence = identity.InputSequence; Frame = identity.Frame; Ordinal = ordinal; }
        public int ActorId { get; }
        public int EntityVersion { get; }
        public long InputSequence { get; }
        public int Frame { get; }
        public int Ordinal { get; }
        public MobaSummonInputIdentity Identity => new MobaSummonInputIdentity(ActorId, EntityVersion, InputSequence, Frame);
        public bool Equals(MobaSummonRequestKey other) => ActorId == other.ActorId && EntityVersion == other.EntityVersion && InputSequence == other.InputSequence && Frame == other.Frame && Ordinal == other.Ordinal;
        public override bool Equals(object obj) => obj is MobaSummonRequestKey other && Equals(other);
        public override int GetHashCode() { unchecked { var h = ActorId; h = h * 397 ^ EntityVersion; h = h * 397 ^ InputSequence.GetHashCode(); h = h * 397 ^ Frame; return h * 397 ^ Ordinal; } }
    }

    internal readonly struct MobaSummonRequestResult
    {
        public MobaSummonRequestResult(MobaSummonRequestKey key, bool accepted, int summonActorId)
        { Key = key; Accepted = accepted; SummonActorId = summonActorId; Frame = key.Frame; }
        public MobaSummonRequestKey Key { get; }
        public bool Accepted { get; }
        public int SummonActorId { get; }
        public int Frame { get; }
    }

    internal readonly struct MobaSummonRollbackEntry
    {
        public MobaSummonRollbackEntry(int rootOwnerActorId, int ownerActorId, int actorId, in SummonSourceContext source,
            in MobaSkillRuntimeRetainHandle retain)
        { RootOwnerActorId = rootOwnerActorId; OwnerActorId = ownerActorId; ActorId = actorId; Source = source; Retain = retain; }
        public int RootOwnerActorId { get; }
        public int OwnerActorId { get; }
        public int ActorId { get; }
        public SummonSourceContext Source { get; }
        public MobaSkillRuntimeRetainHandle Retain { get; }
    }

    [WorldService(typeof(MobaSummonService))]
    public sealed class MobaSummonService :
        IMobaRuntimeObjectBootstrapContributor,
        IService
    {
        [WorldInject] private ActorIdAllocator _actorIds = null;
        [WorldInject] private MobaActorRegistry _registry = null;
        [WorldInject] private MobaEntityManager _entities = null;
        [WorldInject] private AbilityKit.Demo.Moba.Services.EntityConstruction.ActorEntityInitPipeline _generator = null;
        [WorldInject] private MobaConfigDatabase _config = null;
        [WorldInject] private MobaComponentTemplateService _componentTemplates = null;
        [WorldInject] private AbilityKit.Triggering.Eventing.IEventBus _eventBus = null;
        [WorldInject(required: false)] private IFrameTime _frameTime = null;
        [WorldInject(required: false)] private IWorldClock _clock = null;
        [WorldInject] private MobaExecutionContextRegistry _executionContexts = null;
        [WorldInject(required: false)] private IMobaActorSpawnService _actorSpawn = null;
        [WorldInject(required: false)] private MobaActorSpawnSnapshotService _spawnSnapshots = null;
        [WorldInject(required: false)] private MobaPresentationCueSnapshotService _presentationCues = null;
        [WorldInject(required: false)] private MobaActorDespawnSnapshotService _despawnSnapshots = null;
        [WorldInject(required: false)] private IMobaTemporaryEntityLifecycleService _lifecycle = null;
        [WorldInject(required: false)] private MobaSkillCastRuntimeService _skillRuntimes = null;
        [WorldInject(required: false)] private MobaBrainService _brains = null;
        [WorldInject(required: false)] private MobaSkillParamModifierService _paramModifiers = null;
        [WorldInject(required: false)] private IMobaBattleDiagnosticEventSink _eventCollector = null;
        [WorldInject(required: false)] private IMobaRuntimeObjectLifecycleHook _objectLifecycle = null;
        [WorldInject(required: false)] private IMobaRuntimeObjectBootstrapRegistry _objectBootstrap = null;
        [WorldInject(required: false)] private MobaTriggerPlanSubscriptionService _triggerSubscriptions = null;

        private bool _objectBootstrapRegistered;

        private enum SummonOverflowPolicy
        {
            ReplaceOldest = 0,
            RejectNew = 1,
            ReplaceNewest = 2,
            AllowOverflow = 3,
        }

        private readonly Dictionary<int, List<int>> _summonsByRootOwner = new Dictionary<int, List<int>>();
        private readonly Stack<List<int>> _rollbackOwnerLists = new Stack<List<int>>();
        private readonly Dictionary<int, SummonSourceContext> _sourceBySummonActorId = new Dictionary<int, SummonSourceContext>();
        private readonly Dictionary<int, MobaSkillRuntimeRetainHandle> _skillRuntimeRetainsBySummonActorId = new Dictionary<int, MobaSkillRuntimeRetainHandle>();
        private readonly Dictionary<MobaSummonRequestKey, MobaSummonRequestResult> _requestResults = new Dictionary<MobaSummonRequestKey, MobaSummonRequestResult>();
        private readonly Dictionary<MobaSummonInputIdentity, int> _nextRequestOrdinals = new Dictionary<MobaSummonInputIdentity, int>();
        private readonly List<int> _queryBuffer = new List<int>(16);

        public int ActiveCount => CountAllTrackedSummons();

        internal long ValidateLiveRollbackBirth(global::ActorEntity actor, int birthFrame)
        {
            var actorId = actor.actorId.Value;
            if (!actor.hasOwnerLink || !_sourceBySummonActorId.TryGetValue(actorId, out var source) ||
                !source.IsValid || source.SummonActorId != actorId || source.SummonConfigId != actor.summonMeta.SummonId ||
                source.SourceActorId != actor.ownerLink.OwnerActorId ||
                !_summonsByRootOwner.TryGetValue(actor.ownerLink.RootOwnerActorId, out var owned) || !owned.Contains(actorId) ||
                !_executionContexts.TryGet(source.SourceContextId, out var node) || node.IsEnded ||
                node.Kind != MobaExecutionKind.SummonSpawn || node.CreatedFrame != birthFrame ||
                node.SourceActorId != source.SourceActorId || node.TargetActorId != actorId ||
                node.ConfigId != source.SummonConfigId || node.RootContextId != source.RootContextId ||
                node.OwnerContextId != source.OwnerContextId)
                throw new InvalidOperationException($"Summon {actorId} has no matching rollback birth source or owner.");

            var hasRetain = _skillRuntimeRetainsBySummonActorId.TryGetValue(actorId, out var retain);
            if (hasRetain != source.SkillRuntimeHandle.IsValid || hasRetain &&
                (!retain.IsValid || !retain.Runtime.Equals(source.SkillRuntimeHandle) ||
                 retain.Child.Kind != MobaSkillRuntimeChildKind.Summon || retain.Child.ChildId != actorId ||
                 retain.Child.ContextId != source.SourceContextId || retain.Child.ConfigId != source.SummonConfigId ||
                 _skillRuntimes == null || !_skillRuntimes.TryFindRetain(retain.Runtime, retain.Child, out var actual) ||
                 !actual.Equals(retain) || actual.Child.ContextId != retain.Child.ContextId || actual.Child.ConfigId != retain.Child.ConfigId))
                throw new InvalidOperationException($"Summon {actorId} has an invalid rollback SkillRuntime retain.");
            return source.SourceContextId;
        }

        internal MobaSummonRollbackState CaptureRollbackState()
        {
            var entries = new List<MobaSummonRollbackEntry>();
            var requests = new List<MobaSummonRequestResult>(_requestResults.Count);
            var nextOrdinals = new List<KeyValuePair<MobaSummonInputIdentity, int>>(_nextRequestOrdinals.Count);
            CaptureRollbackState(entries, requests, nextOrdinals);
            return new MobaSummonRollbackState(entries.ToArray(), requests.ToArray(), nextOrdinals.ToArray());
        }

        /// <summary>
        /// 按快照顺序填充调用方独占的缓冲，服务不保存这些列表。
        /// </summary>
        internal void CaptureRollbackState(List<MobaSummonRollbackEntry> entries, List<MobaSummonRequestResult> requests,
            List<KeyValuePair<MobaSummonInputIdentity, int>> nextOrdinals)
        {
            entries.Clear();
            requests.Clear();
            nextOrdinals.Clear();
            foreach (var owner in _summonsByRootOwner)
            {
                if (owner.Value == null) continue;
                foreach (var actorId in owner.Value)
                {
                    var ownerActorId = owner.Key;
                    if (_registry != null && _registry.TryGet(actorId, out var entity) && entity != null &&
                        entity.hasOwnerLink && entity.ownerLink != null)
                        ownerActorId = entity.ownerLink.OwnerActorId;
                    _sourceBySummonActorId.TryGetValue(actorId, out var source);
                    _skillRuntimeRetainsBySummonActorId.TryGetValue(actorId, out var retain);
                    entries.Add(new MobaSummonRollbackEntry(owner.Key, ownerActorId, actorId, in source, in retain));
                }
            }
            entries.Sort((left, right) => left.ActorId.CompareTo(right.ActorId));
            foreach (var request in _requestResults.Values) requests.Add(request);
            requests.Sort((left, right) => CompareRequestKeys(left.Key, right.Key));
            foreach (var ordinal in _nextRequestOrdinals) nextOrdinals.Add(ordinal);
            nextOrdinals.Sort((left, right) => CompareInputIdentities(left.Key, right.Key));
        }

        internal void RestoreRollbackState(MobaSummonRollbackState state)
            => RestoreRollbackState(state.Entries, state.Requests ?? Array.Empty<MobaSummonRequestResult>(),
                state.NextOrdinals ?? Array.Empty<KeyValuePair<MobaSummonInputIdentity, int>>());

        /// <summary>
        /// 同步恢复已校验的关系、请求和序号，不保留输入缓冲的引用。
        /// </summary>
        internal void RestoreRollbackState(IReadOnlyList<MobaSummonRollbackEntry> entries,
            IReadOnlyList<MobaSummonRequestResult> requests, IReadOnlyList<KeyValuePair<MobaSummonInputIdentity, int>> nextOrdinals)
        {
            foreach (var previous in _summonsByRootOwner.Values)
            {
                if (previous == null) continue;
                previous.Clear();
                _rollbackOwnerLists.Push(previous);
            }
            _summonsByRootOwner.Clear();
            _sourceBySummonActorId.Clear();
            _skillRuntimeRetainsBySummonActorId.Clear();
            _requestResults.Clear();
            _nextRequestOrdinals.Clear();
            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                if (_registry != null && _registry.TryGet(entry.ActorId, out var entity) && entity != null)
                {
                    if (entry.OwnerActorId > 0)
                        entity.ReplaceOwnerLink(entry.OwnerActorId, entry.RootOwnerActorId);
                    else if (entity.hasOwnerLink)
                        entity.RemoveOwnerLink();
                }
                if (!_summonsByRootOwner.TryGetValue(entry.RootOwnerActorId, out var list))
                {
                    list = _rollbackOwnerLists.Count == 0 ? new List<int>() : _rollbackOwnerLists.Pop();
                    _summonsByRootOwner.Add(entry.RootOwnerActorId, list);
                }
                list.Add(entry.ActorId);
                if (entry.Source.IsValid) _sourceBySummonActorId.Add(entry.ActorId, entry.Source);
                if (entry.Retain.IsValid) _skillRuntimeRetainsBySummonActorId.Add(entry.ActorId, entry.Retain);
            }
            for (var index = 0; index < requests.Count; index++)
            {
                var request = requests[index];
                _requestResults.Add(request.Key, request);
            }
            for (var index = 0; index < nextOrdinals.Count; index++)
            {
                var ordinal = nextOrdinals[index];
                _nextRequestOrdinals.Add(ordinal.Key, ordinal.Value);
            }
            _queryBuffer.Clear();
            _lifecycle?.SetActive(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
        }

        public bool TrySummon(int casterActorId, int summonId, in Vec3 pos)
        {
            return TrySummonInternal(casterActorId, summonId, in pos, hasForward: false, forward: default, sourceContext: default, out _);
        }

        public bool TrySummon(int casterActorId, int summonId, in Vec3 pos, in Vec3 forward)
        {
            return TrySummonInternal(casterActorId, summonId, in pos, hasForward: true, forward: in forward, sourceContext: default, out _);
        }

        public bool TrySummon(int casterActorId, int summonId, in Vec3 pos, in SummonSourceContext sourceContext)
        {
            return TrySummonInternal(casterActorId, summonId, in pos, hasForward: false, forward: default, sourceContext: in sourceContext, out _);
        }

        public bool TrySummon(int casterActorId, int summonId, in Vec3 pos, in Vec3 forward, in SummonSourceContext sourceContext)
        {
            return TrySummonInternal(casterActorId, summonId, in pos, hasForward: true, forward: in forward, sourceContext: in sourceContext, out _);
        }

        public bool TrySummon(int casterActorId, int summonId, in Vec3 pos, in Vec3 forward, in SummonSourceContext sourceContext, out int summonActorId, int durationOverrideMs = 0)
        {
            return TrySummonInternal(casterActorId, summonId, in pos, hasForward: true, forward: in forward, sourceContext: in sourceContext, out summonActorId, durationOverrideMs);
        }

        [MobaModifierConsumes(MobaSkillParamModifierKeys.Summon.Ids.LifetimeMs,
            MobaParameterStage.SummonCreate, MobaModifierSampleTiming.CreateSnapshot)]
        [MobaModifierConsumes(MobaSkillParamModifierKeys.Summon.Ids.InheritRatioScale,
            MobaParameterStage.SummonCreate, MobaModifierSampleTiming.CreateSnapshot)]
        private bool TrySummonInternal(int casterActorId, int summonId, in Vec3 pos, bool hasForward, in Vec3 forward, in SummonSourceContext sourceContext, out int summonActorId, int durationOverrideMs = 0,
            IReadOnlyList<KeyValuePair<BattleAttributeType, float>> birthAttributes = null)
        {
            return TrySummonInternalCore(casterActorId, summonId, in pos, hasForward, in forward, in sourceContext, out summonActorId, durationOverrideMs, birthAttributes);
        }

        private bool TrySummonInternalCore(int casterActorId, int summonId, in Vec3 pos, bool hasForward, in Vec3 forward, in SummonSourceContext sourceContext, out int summonActorId, int durationOverrideMs = 0,
            IReadOnlyList<KeyValuePair<BattleAttributeType, float>> birthAttributes = null)
        {
            summonActorId = 0;
            if (casterActorId <= 0) return false;
            if (summonId <= 0) return false;
            if (durationOverrideMs < 0) return false;
            if (birthAttributes != null)
            {
                var seen = new HashSet<BattleAttributeType>();
                foreach (var item in birthAttributes)
                    if (!Enum.IsDefined(typeof(BattleAttributeType), item.Key) ||
                        !MobaAttributeIds.Get(item.Key).IsValid || !seen.Add(item.Key) ||
                        float.IsNaN(item.Value) || float.IsInfinity(item.Value) || item.Value < 0)
                        return false;
            }
            EnsureObjectBootstrapRegistered();
            if (_actorIds == null || _registry == null || _entities == null) return false;
            if (_config == null) return false;

            if (!_config.TryGetSummon(summonId, out var summon) || summon == null) return false;
            var lifetimeMs = durationOverrideMs > 0 ? durationOverrideMs : summon.LifetimeMs;
            var inheritRatioScale = 1f;
            if (_paramModifiers != null)
            {
                var skillHandle = sourceContext.SkillRuntimeHandle;
                var record = MobaParameterRecord.FromSkillRuntime(MobaParameterStage.SummonCreate,
                    _skillRuntimes, in skillHandle, summonTemplateId: summonId);
                try
                {
                    lifetimeMs = _paramModifiers.Summon.ResolveLifetimeMs(casterActorId, lifetimeMs, in record);
                    inheritRatioScale = _paramModifiers.Summon.ResolveInheritRatioScale(
                        casterActorId, inheritRatioScale, in record);
                }
                catch (InvalidOperationException ex)
                {
                    Log.Warning($"[MobaSummonService] summon lifetime rejected. summonId={summonId} casterActorId={casterActorId} error={ex.Message}");
                    return false;
                }
            }
            if (lifetimeMs < 0) return false;

            if (!_entities.TryGetActorEntity(casterActorId, out var caster) || caster == null || !caster.hasTransform)
            {
                return false;
            }

            if (_actorSpawn == null) return false;

            var rootOwner = OwnerLinkUtil.ResolveRootOwner(caster);
            if (rootOwner <= 0) rootOwner = casterActorId;
            if (!PrepareCapacityForSummon(rootOwner, summonId, summon.MaxAlivePerOwner, summon.OverflowPolicy))
            {
                _lifecycle?.RecordRejected(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
                Log.Warning($"[MobaSummonService] summon rejected by overflow policy. summonId={summonId} casterActorId={casterActorId} rootOwner={rootOwner} maxAlive={summon.MaxAlivePerOwner} policy={summon.OverflowPolicy}");
                return false;
            }

            var actorId = _actorIds.Next();

            var spec = MobaConverter.ToSummonActorBuildSpec(actorId, summonId, summon, caster, in pos, hasForward, in forward);
            var request = MobaActorSpawnRequest.FromSpec(in spec);
            request.PostSetup = new MobaActorSpawnPostSetup
            {
                SetOwnerLink = true,
                OwnerActorId = casterActorId,
                RootOwnerActorId = rootOwner,
                SetSummonMeta = true,
                SummonId = summonId,
                DespawnOnOwnerDie = summon.DespawnOnOwnerDie,
                SetLifetime = lifetimeMs > 0,
                LifetimeEndTimeMs = lifetimeMs > 0 ? NowMs() + lifetimeMs : 0L,
                SetModelId = summon.ModelId > 0,
                ModelId = summon.ModelId,
                SetBrain = summon.BrainId > 0,
                BrainId = summon.BrainId,
                BrainOwnerActorId = rootOwner,
                BrainSourceKind = (int)MobaActorBuildSourceKind.Summon,
                BrainSourceId = summonId,
            };

            if (!_actorSpawn.TrySpawn(in request, out var spawnResult) || !spawnResult.Success)
            {
                _lifecycle?.RecordRejected(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
                Log.Warning($"[MobaSummonService] spawn failed. summonId={summonId} actorId={actorId} casterActorId={casterActorId} error={spawnResult.Error}");
                return false;
            }

            var spawnSourceContext = default(SummonSourceContext);
            var createdContextId = 0L;
            try
            {
                var entity = spawnResult.Entity;
                if (entity == null)
                {
                    throw new InvalidOperationException(
                        $"Summon spawn returned no entity. summonId={summonId} actorId={actorId}");
                }

                spawnSourceContext = CreateSpawnSourceContext(
                    casterActorId,
                    actorId,
                    summonId,
                    in sourceContext,
                    out createdContextId);

                if (_generator != null)
                {
                    _generator.InitializeFromAttributeTemplate(entity, summon.AttributeTemplateId);
                }

                // 继承属性配置：按 施法者属性 × Ratio + Add 覆写召唤物属性基础值
                TryApplyInheritAttributes(entity, caster, summon, inheritRatioScale);

                if (birthAttributes != null)
                {
                    if (!entity.hasAttributeGroup || entity.attributeGroup.Group == null)
                        throw new InvalidOperationException("Summon birth attributes require an initialized attribute group.");
                    foreach (var item in birthAttributes)
                        entity.attributeGroup.Group.SetBase(MobaAttributeIds.Get(item.Key), item.Value);
                    new MobaActorAttributeInitializer().InitializeBirthResources(entity);
                }

                TryApplyDefaultComponentTemplates(entity, summon.DefaultComponentTemplateIds);

                TryInitSkillLoadout(entity, summon.SkillIds, summon.PassiveSkillIds);

                // Summons are usually created from the skill pipeline, which runs
                // after BrainTick. Bind the configured behavior runtime now so a
                // generated summon is fully initialized in its creation frame.
                // The behavior itself is still ticked by MobaBrainSystem on the
                // next ordered BrainTick; this avoids executing a decision out of
                // system order while removing the hidden one-frame activation gap.
                if (_brains != null && entity.hasActorBrain)
                {
                    _brains.EnsureBehavior(entity);
                }

                TrackSummon(rootOwner, actorId);
                TrackSourceContext(actorId, in spawnSourceContext);
                if (spawnSourceContext.SkillRuntimeHandle.IsValid && !RetainSkillRuntime(actorId, summonId, in spawnSourceContext))
                {
                    throw new InvalidOperationException($"Summon failed to retain parent skill runtime. summonId={summonId} actorId={actorId} runtime={spawnSourceContext.SkillRuntimeHandle}");
                }
                _lifecycle?.RecordSpawn(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);

                if (_spawnSnapshots != null &&
                    !_spawnSnapshots.TryEnqueueActorSpawn(
                        _registry,
                        actorId,
                        AbilityKit.Protocol.Moba.StateSync.SpawnEntityKind.Summon,
                        summonId,
                        casterActorId))
                {
                    Log.Warning($"[MobaSummonService] failed to enqueue summon spawn presentation. summonId={summonId} actorId={actorId}");
                }

                PublishSummonEvent(MobaSummonTriggering.Bound.Spawned, rootOwner, casterActorId, actorId, summonId, (int)SummonDespawnReason.None, in spawnSourceContext);
                PublishSummonEvent(MobaSummonTriggering.Bound.SpawnedByOwner(rootOwner), rootOwner, casterActorId, actorId, summonId, (int)SummonDespawnReason.None, in spawnSourceContext);

                PublishSummonObjectLifecycle(
                    MobaRuntimeObjectLifecycleStage.Created,
                    actorId,
                    summonId,
                    casterActorId,
                    rootOwner,
                    in spawnSourceContext);
                CollectSummonSpawned(actorId, summonId, in spawnSourceContext);

                if (summon.SpawnVfxId > 0 && _presentationCues != null)
                {
                    MobaPresentationRequestReporter.ReportPlay(_presentationCues, _config, new PresentationEventArgs
                    {
                        EventId = MobaPresentationTriggering.Events.Play,
                        TemplateId = summon.SpawnVfxId,
                        SourceActorId = casterActorId,
                        TargetActorId = actorId,
                        SourceContextId = spawnSourceContext.SourceContextId,
                        RootContextId = spawnSourceContext.RootContextId,
                        OwnerContextId = spawnSourceContext.OwnerContextId,
                        Positions = new[] { entity.transform.Value.Position },
                    });
                }

                summonActorId = actorId;
                return true;
            }
            catch (Exception ex)
            {
                CompensateFailedSpawn(
                    in spawnResult,
                    rootOwner,
                    actorId,
                    summonId,
                    in spawnSourceContext,
                    createdContextId);
                _lifecycle?.RecordRejected(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
                Log.Exception(ex, $"[MobaSummonService] summon post-spawn initialization failed (summonId={summonId}, actorId={actorId}, casterActorId={casterActorId})");
                return false;
            }
        }

        private void TryApplyInheritAttributes(global::ActorEntity entity, global::ActorEntity caster,
            Config.BattleDemo.MO.SummonMO summon, float inheritRatioScale)
        {
            if (summon.InheritAttributeConfigId <= 0) return;
            if (_config == null) return;
            if (!_config.TryGetSummonAttrInherit(summon.InheritAttributeConfigId, out var inherit) || inherit == null) return;
            if (inherit.Scales == null || inherit.Scales.Count == 0) return;
            if (entity == null || caster == null) return;
            if (!entity.hasAttributeGroup || entity.attributeGroup.Group == null) return;
            if (!caster.hasAttributeGroup || caster.attributeGroup.Group == null) return;

            var summonGroup = entity.attributeGroup.Group;
            var casterGroup = caster.attributeGroup.Group;

            for (int i = 0; i < inherit.Scales.Count; i++)
            {
                var scale = inherit.Scales[i];
                if (scale.AttrId <= 0) continue;

                var attrId = Attributes.MobaAttributeIds.Get((BattleAttributeType)scale.AttrId);
                if (attrId.Equals(default(AbilityKit.Attributes.Core.AttributeId))) continue;

                var casterValue = casterGroup.GetValue(attrId);
                var inherited = casterValue * (scale.Ratio * inheritRatioScale) + scale.Add;
                summonGroup.SetBase(attrId, inherited);
            }
        }

        private void TryApplyDefaultComponentTemplates(global::ActorEntity entity, IReadOnlyList<int> templateIds)
        {
            if (templateIds == null || templateIds.Count == 0) return;

            if (_componentTemplates == null)
            {
                throw new InvalidOperationException("MobaSummonService requires MobaComponentTemplateService when summon default component templates are configured.");
            }

            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            for (int i = 0; i < templateIds.Count; i++)
            {
                var id = templateIds[i];
                if (id <= 0)
                {
                    throw new InvalidOperationException($"Summon default component template id must be positive. index={i}, templateId={id}");
                }

                _componentTemplates.Apply(entity, id);
            }
        }

        public bool TryDespawn(int summonActorId, SummonDespawnReason reason)
        {
            if (summonActorId <= 0) return false;
            if (_registry == null) return false;
            if (!_registry.TryGet(summonActorId, out var e) || e == null) return false;

            ActorLifecycleRequests.RequestDespawn(e, CurrentFrame, ToActorDespawnReason(reason));

            return true;
        }

        internal bool CanRetainExpired(global::ActorEntity entity) => entity.hasSummonMeta && !entity.isFlyingProjectileTag &&
            !entity.hasProjectileLauncher &&
            _entities != null && _entities.TryGetActorRollbackCommands(out var commands) && commands.RetainsNaturalExpiry;

        public bool ExecuteRequestedDespawn(int summonActorId, SummonDespawnReason reason)
        {
            if (summonActorId <= 0) return false;
            if (_registry == null) return false;

            if (!_registry.TryGet(summonActorId, out var e) || e == null) return false;

            var rootOwner = 0;
            var owner = 0;
            var summonId = 0;

            if (e.hasOwnerLink && e.ownerLink != null)
            {
                owner = e.ownerLink.OwnerActorId;
                rootOwner = e.ownerLink.RootOwnerActorId;
            }
            if (rootOwner <= 0) rootOwner = owner;
            if (e.hasSummonMeta && e.summonMeta != null) summonId = e.summonMeta.SummonId;

            // Brain 行为树拥有独立于 ActorEntity 的 BehaviorRuntime。召唤物实体销毁前必须
            // 先释放 Brain，否则 BrainSystem 后续 Tick 仍会驱动已失效 Actor 的决策，且
            // Decision/黑板资源会一直留在 BehaviorManager 中。
            var retain = reason == SummonDespawnReason.Timeout && CanRetainExpired(e);
            if (retain)
            {
                _brains.RetainExpiredBrain(e);
            }
            else if (_brains != null && e.hasActorBrain)
            {
                _brains.DeactivateBrain(e);
            }

            // Summon cleanup returns before MobaActorDespawnCleanupSystem reaches
            // its generic snapshot branch. Emit the actor despawn contract here so
            // remote/view worlds can release the temporary summon entity as well.
            _despawnSnapshots?.Enqueue(summonActorId, (byte)ToActorDespawnReason(reason));

            _triggerSubscriptions?.StopActorBindings(e);
            if (new MobaActorSpawnRegistrar(_registry, _entities).Unregister(
                summonActorId,
                out _,
                publishDespawn: true))
            {
                _spawnSnapshots?.CancelPendingActorSpawn(summonActorId);
            }

            UntrackSummon(rootOwner, summonActorId);
            var sourceContext = ConsumeSourceContext(summonActorId);
            ReleaseSkillRuntime(summonActorId, summonId);
            EndSpawnContext(in sourceContext, reason);
            _lifecycle?.RecordDespawn(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
            if (reason == SummonDespawnReason.ReplacedByLimit) _lifecycle?.RecordReplaced(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
            CollectSummonEnded(summonActorId, summonId, (int)reason, in sourceContext);
            PublishSummonObjectLifecycle(
                MobaRuntimeObjectLifecycleStage.Destroyed,
                summonActorId,
                summonId,
                owner,
                rootOwner,
                in sourceContext,
                (int)reason);

            if (reason == SummonDespawnReason.Killed)
            {
                PublishSummonEvent(MobaSummonTriggering.Bound.Died, rootOwner, owner, summonActorId, summonId, (int)reason, in sourceContext);
                if (rootOwner > 0)
                {
                    PublishSummonEvent(MobaSummonTriggering.Bound.DiedByOwner(rootOwner), rootOwner, owner, summonActorId, summonId, (int)reason, in sourceContext);
                }
            }

            PublishSummonEvent(MobaSummonTriggering.Bound.Despawned, rootOwner, owner, summonActorId, summonId, (int)reason, in sourceContext);
            if (rootOwner > 0)
            {
                PublishSummonEvent(MobaSummonTriggering.Bound.DespawnedByOwner(rootOwner), rootOwner, owner, summonActorId, summonId, (int)reason, in sourceContext);
            }

            if (retain)
            {
                _registry.RetainExpiredActor(summonActorId, e, CurrentFrame);
                return true;
            }

            try { e.Destroy(); }
            catch (Exception ex) { Log.Exception(ex, $"[MobaSummonService] destroy summon entity failed (summonActorId={summonActorId}, summonId={summonId})"); }

            return true;
        }

        private void PublishSummonObjectLifecycle(
            MobaRuntimeObjectLifecycleStage stage,
            int summonActorId,
            int summonId,
            int ownerActorId,
            int rootOwnerActorId,
            in SummonSourceContext sourceContext,
            int endReason = 0)
        {
            EnsureObjectBootstrapRegistered();
            var hook = _objectLifecycle;
            if (hook == null || !hook.IsEnabled || summonActorId <= 0) return;
            PublishSummonObjectLifecycleTo(
                hook,
                stage,
                summonActorId,
                summonId,
                ownerActorId,
                rootOwnerActorId,
                in sourceContext,
                CurrentFrame,
                endReason);
        }

        void IMobaRuntimeObjectBootstrapContributor.CaptureActiveRuntimeObjects(
            IMobaRuntimeObjectLifecycleHook hook,
            int frame)
        {
            foreach (var pair in _sourceBySummonActorId)
            {
                var summonActorId = pair.Key;
                var sourceContext = pair.Value;
                var ownerActorId = sourceContext.SourceActorId;
                var rootOwnerActorId = ownerActorId;
                if (_registry != null &&
                    _registry.TryGet(summonActorId, out var entity) &&
                    entity != null && entity.hasOwnerLink && entity.ownerLink != null)
                {
                    ownerActorId = entity.ownerLink.OwnerActorId;
                    rootOwnerActorId = entity.ownerLink.RootOwnerActorId;
                }

                PublishSummonObjectLifecycleTo(
                    hook,
                    MobaRuntimeObjectLifecycleStage.Created,
                    summonActorId,
                    sourceContext.SummonConfigId,
                    ownerActorId,
                    rootOwnerActorId,
                    in sourceContext,
                    frame);
            }
        }

        private static void PublishSummonObjectLifecycleTo(
            IMobaRuntimeObjectLifecycleHook hook,
            MobaRuntimeObjectLifecycleStage stage,
            int summonActorId,
            int summonId,
            int ownerActorId,
            int rootOwnerActorId,
            in SummonSourceContext sourceContext,
            int frame,
            int endReason = 0)
        {
            if (hook == null || !hook.IsEnabled || summonActorId <= 0) return;
            var observation = new MobaRuntimeObjectLifecycleObservation(
                stage,
                MobaRuntimeObjectKind.Summon,
                summonActorId,
                frame,
                MobaRuntimeObjectDefinitionKind.Summon,
                summonId,
                relatedActorId: summonActorId,
                ownerActorId: rootOwnerActorId > 0 ? rootOwnerActorId : ownerActorId,
                sourceActorId: sourceContext.SourceActorId > 0
                    ? sourceContext.SourceActorId
                    : ownerActorId,
                targetActorId: summonActorId,
                rootContextId: sourceContext.RootContextId,
                contextId: sourceContext.SourceContextId,
                endReason: endReason);
            hook.TryObserve(in observation);
        }

        private void EnsureObjectBootstrapRegistered()
        {
            if (_objectBootstrapRegistered) return;
            var registry = _objectBootstrap;
            if (registry != null && registry.Register(this))
                _objectBootstrapRegistered = true;
        }

        public int GetAliveCount(int rootOwnerActorId, int summonId = 0)
        {
            _queryBuffer.Clear();
            TryGetSummons(rootOwnerActorId, _queryBuffer, summonId);
            return _queryBuffer.Count;
        }

        public bool TryGetSummons(int rootOwnerActorId, List<int> results, int summonId = 0)
        {
            if (results == null) return false;
            results.Clear();
            if (rootOwnerActorId <= 0) return false;
            if (!_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var list) || list == null) return false;

            CompactTrackedSummons(rootOwnerActorId, list);
            for (var i = 0; i < list.Count; i++)
            {
                var actorId = list[i];
                if (!IsTrackedSummon(actorId, summonId)) continue;
                results.Add(actorId);
            }

            return results.Count > 0;
        }

        /// <summary>
        /// 按 ActorId 收集根主人名下指定模板的存活召唤物，不修改召唤名单。
        /// </summary>
        internal void CollectLivingSummons(int rootOwnerActorId, int summonId, List<int> results)
        {
            results.Clear();
            if (rootOwnerActorId <= 0 || summonId <= 0 ||
                !_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var owned)) return;

            var nowMs = NowMs();
            foreach (var actorId in owned)
            {
                if (!_registry.TryGet(actorId, out var actor) || actor == null || !actor.isEnabled ||
                    !actor.hasSummonMeta || actor.summonMeta.SummonId != summonId ||
                    !actor.hasOwnerLink || actor.ownerLink.RootOwnerActorId != rootOwnerActorId ||
                    actor.hasActorDespawnRequest || !actor.hasAttributeGroup || new MobaAttrs(actor).Hp <= 0f ||
                    (actor.hasLifetime && actor.lifetime.EndTimeMs > 0 && nowMs >= actor.lifetime.EndTimeMs)) continue;
                results.Add(actorId);
            }
            results.Sort();
        }

        public int RemoveSummons(int rootOwnerActorId, int summonId, bool removeAll, SummonDespawnReason reason)
        {
            if (rootOwnerActorId <= 0) return 0;
            if (!_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var list) || list == null) return 0;

            CompactTrackedSummons(rootOwnerActorId, list);
            _queryBuffer.Clear();
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var actorId = list[i];
                if (!IsTrackedSummon(actorId, summonId)) continue;
                _queryBuffer.Add(actorId);
                if (!removeAll) break;
            }

            var removed = 0;
            for (var i = 0; i < _queryBuffer.Count; i++)
            {
                if (TryDespawn(_queryBuffer[i], reason)) removed++;
            }

            _queryBuffer.Clear();
            return removed;
        }

        public MobaSummonRequestTicket ReserveInputRequest(in MobaSummonInputIdentity identity)
        {
            if (!identity.IsValid) return default;
            _nextRequestOrdinals.TryGetValue(identity, out var ordinal);
            if (ordinal == int.MaxValue) throw new InvalidOperationException("Summon request ordinal overflow.");
            ordinal++;
            _nextRequestOrdinals[identity] = ordinal;
            return new MobaSummonRequestTicket(identity, ordinal);
        }

        public bool TryGetInputRequestResult(in MobaSummonRequestTicket ticket, out bool accepted, out int summonActorId)
        {
            if (ticket.IsValid && _requestResults.TryGetValue(new MobaSummonRequestKey(ticket.Identity, ticket.Ordinal), out var result))
            {
                accepted = result.Accepted;
                summonActorId = result.SummonActorId;
                return true;
            }
            accepted = false;
            summonActorId = 0;
            return false;
        }

        /// <summary>
        /// 按原输入请求去重创建召唤物；出生属性须已求值且有效。
        /// 显式属性在模板与继承之后应用，再初始化生命和法力资源。
        /// 同一请求返回原结果，不重复应用出生属性。
        /// </summary>
        public bool TrySummon(
            in MobaSummonRequestTicket ticket,
            int casterActorId,
            int summonId,
            in Vec3 pos,
            in Vec3 forward,
            in SummonSourceContext sourceContext,
            out int summonActorId,
            int durationOverrideMs = 0,
            IReadOnlyList<KeyValuePair<BattleAttributeType, float>> birthAttributes = null)
        {
            if (!ticket.IsValid)
                return TrySummonInternal(casterActorId, summonId, in pos, true, in forward, in sourceContext, out summonActorId, durationOverrideMs, birthAttributes);
            var key = new MobaSummonRequestKey(ticket.Identity, ticket.Ordinal);
            if (_requestResults.TryGetValue(key, out var prior))
            {
                summonActorId = prior.SummonActorId;
                return prior.Accepted;
            }
            var accepted = TrySummonInternalCore(casterActorId, summonId, in pos, true, in forward,
                in sourceContext, out summonActorId, durationOverrideMs, birthAttributes);
            _requestResults.Add(key, new MobaSummonRequestResult(key, accepted, summonActorId));
            return accepted;
        }

        public void RejectInputRequest(in MobaSummonRequestTicket ticket)
        {
            if (!ticket.IsValid) return;
            var key = new MobaSummonRequestKey(ticket.Identity, ticket.Ordinal);
            if (!_requestResults.ContainsKey(key))
                _requestResults.Add(key, new MobaSummonRequestResult(key, false, 0));
        }

        public void PruneConfirmedRequests(int confirmedFrame)
        {
            if (confirmedFrame < 0 || _requestResults.Count == 0) return;
            var expired = new List<MobaSummonRequestKey>();
            foreach (var pair in _requestResults)
                if (pair.Value.Frame <= confirmedFrame) expired.Add(pair.Key);
            for (var i = 0; i < expired.Count; i++)
                _requestResults.Remove(expired[i]);
        }

        private static int CompareRequestKeys(MobaSummonRequestKey left, MobaSummonRequestKey right)
        {
            var value = left.ActorId.CompareTo(right.ActorId);
            if (value != 0) return value;
            value = left.EntityVersion.CompareTo(right.EntityVersion);
            if (value != 0) return value;
            value = left.InputSequence.CompareTo(right.InputSequence);
            if (value != 0) return value;
            value = left.Frame.CompareTo(right.Frame);
            return value != 0 ? value : left.Ordinal.CompareTo(right.Ordinal);
        }

        private static int CompareInputIdentities(MobaSummonInputIdentity left, MobaSummonInputIdentity right)
        {
            var value = left.ActorId.CompareTo(right.ActorId);
            if (value != 0) return value;
            value = left.EntityVersion.CompareTo(right.EntityVersion);
            if (value != 0) return value;
            value = left.InputSequence.CompareTo(right.InputSequence);
            return value != 0 ? value : left.Frame.CompareTo(right.Frame);
        }

        /// <summary>
        /// Despawns only summons configured to follow their root owner's death.
        /// A dead hero remains registered during its death/respawn lifecycle, so
        /// registry absence alone cannot implement DespawnOnOwnerDie.
        /// </summary>
        public int DespawnOnRootOwnerDeath(int rootOwnerActorId)
        {
            if (rootOwnerActorId <= 0) return 0;
            if (!_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var list) || list == null) return 0;

            CompactTrackedSummons(rootOwnerActorId, list);
            // Despawn requests can publish lifecycle events synchronously. Keep
            // this snapshot local so a reentrant summon query cannot overwrite it.
            var summonsToDespawn = new List<int>(list.Count);
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var actorId = list[i];
                if (!IsTrackedSummon(actorId, 0)) continue;
                if (!_entities.TryGetActorEntity(actorId, out var entity) || entity == null
                    || !entity.hasSummonMeta || entity.summonMeta == null
                    || !entity.summonMeta.DespawnOnOwnerDie)
                    continue;
                summonsToDespawn.Add(actorId);
            }

            var removed = 0;
            for (var i = 0; i < summonsToDespawn.Count; i++)
            {
                if (TryDespawn(summonsToDespawn[i], SummonDespawnReason.OwnerDead)) removed++;
            }

            return removed;
        }

        private int CountAllTrackedSummons()
        {
            var count = 0;
            foreach (var kv in _summonsByRootOwner)
            {
                var list = kv.Value;
                if (list == null) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    if (IsTrackedSummon(list[i], 0)) count++;
                }
            }

            return count;
        }

        private void TrackSummon(int rootOwnerActorId, int summonActorId)
        {
            if (rootOwnerActorId <= 0) return;

            if (!_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var list) || list == null)
            {
                list = new List<int>(8);
                _summonsByRootOwner[rootOwnerActorId] = list;
            }

            if (!list.Contains(summonActorId)) list.Add(summonActorId);
        }

        private bool PrepareCapacityForSummon(int rootOwnerActorId, int summonId, int maxAlivePerOwner, int overflowPolicy)
        {
            if (rootOwnerActorId <= 0) return false;
            if (maxAlivePerOwner <= 0) return true;

            if (!_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var list) || list == null)
            {
                return true;
            }

            CompactTrackedSummons(rootOwnerActorId, list);
            var count = CountTrackedSummons(list, summonId);
            if (count < maxAlivePerOwner) return true;

            var policy = (SummonOverflowPolicy)overflowPolicy;
            switch (policy)
            {
                case SummonOverflowPolicy.RejectNew:
                    return false;
                case SummonOverflowPolicy.AllowOverflow:
                    return true;
                case SummonOverflowPolicy.ReplaceNewest:
                    return TryDespawn(FindNewestTrackedSummon(list, summonId), SummonDespawnReason.ReplacedByLimit);
                case SummonOverflowPolicy.ReplaceOldest:
                default:
                    return TryDespawn(FindOldestTrackedSummon(list, summonId), SummonDespawnReason.ReplacedByLimit);
            }
        }

        private void UntrackSummon(int rootOwnerActorId, int summonActorId)
        {
            if (rootOwnerActorId <= 0) return;
            if (!_summonsByRootOwner.TryGetValue(rootOwnerActorId, out var list) || list == null) return;
            list.Remove(summonActorId);
            if (list.Count == 0) _summonsByRootOwner.Remove(rootOwnerActorId);
        }

        private PruneScratch _availablePrune;

        /// <summary>
        /// 单次回滚清理独占的名单和键缓冲。各索引分阶段处理，回调重入时不共享临时数据。
        /// </summary>
        private sealed class PruneScratch
        {
            internal readonly HashSet<int> Confirmed = new HashSet<int>();
            internal readonly List<int> Keys = new List<int>();
        }

        /// <summary>
        /// 按调用开始时的确认名单清理预测召唤物，保留存活召唤物的原有次序。
        /// </summary>
        public void PruneRollbackActors(IReadOnlyCollection<int> confirmedActorIds)
        {
            if (confirmedActorIds == null) throw new ArgumentNullException(nameof(confirmedActorIds));
            var scratch = System.Threading.Interlocked.Exchange(ref _availablePrune, null) ?? new PruneScratch();
            try
            {
                var confirmed = scratch.Confirmed;
                confirmed.Clear();
                if (confirmedActorIds is HashSet<int> set)
                {
                    foreach (var id in set) confirmed.Add(id);
                }
                else if (confirmedActorIds is int[] array)
                {
                    foreach (var id in array) confirmed.Add(id);
                }
                else if (confirmedActorIds is List<int> list)
                {
                    foreach (var id in list) confirmed.Add(id);
                }
                else confirmed.UnionWith(confirmedActorIds);
                PruneConfirmedActors(confirmed, scratch.Keys);
            }
            finally { System.Threading.Interlocked.CompareExchange(ref _availablePrune, scratch, null); }
        }

        private void PruneConfirmedActors(HashSet<int> confirmed, List<int> keys)
        {
            keys.Clear();
            keys.AddRange(_summonsByRootOwner.Keys);
            foreach (var owner in keys)
            {
                var list = _summonsByRootOwner[owner];
                var kept = 0;
                for (var index = 0; index < list.Count; index++)
                {
                    var id = list[index];
                    if (!confirmed.Contains(id)) continue;
                    if (kept != index) list[kept] = id;
                    kept++;
                }
                if (kept < list.Count) list.RemoveRange(kept, list.Count - kept);
                if (list.Count == 0) _summonsByRootOwner.Remove(owner);
            }

            keys.Clear();
            keys.AddRange(_sourceBySummonActorId.Keys);
            foreach (var id in keys)
            {
                if (confirmed.Contains(id)) continue;
                _spawnSnapshots?.CancelPendingActorSpawn(id);
                _sourceBySummonActorId.Remove(id);
            }

            keys.Clear();
            keys.AddRange(_skillRuntimeRetainsBySummonActorId.Keys);
            foreach (var id in keys)
                if (!confirmed.Contains(id)) _skillRuntimeRetainsBySummonActorId.Remove(id);
            _queryBuffer.Clear();
            _lifecycle?.SetActive(MobaTemporaryEntityKind.Summon, ActiveCount, CurrentFrame);
        }

        private void TrackSourceContext(int summonActorId, in SummonSourceContext sourceContext)
        {
            if (summonActorId <= 0) return;
            if (!sourceContext.IsValid) return;
            _sourceBySummonActorId[summonActorId] = sourceContext;
        }

        private SummonSourceContext ConsumeSourceContext(int summonActorId)
        {
            if (summonActorId <= 0) return default;
            if (!_sourceBySummonActorId.TryGetValue(summonActorId, out var sourceContext)) return default;
            _sourceBySummonActorId.Remove(summonActorId);
            return sourceContext;
        }

        private bool RetainSkillRuntime(int summonActorId, int summonId, in SummonSourceContext sourceContext)
        {
            if (summonActorId <= 0) return false;
            if (_skillRuntimes == null) return false;
            if (!sourceContext.SkillRuntimeHandle.IsValid) return false;
            if (_skillRuntimeRetainsBySummonActorId.ContainsKey(summonActorId)) return true;

            var child = new MobaSkillRuntimeChildRef(MobaSkillRuntimeChildKind.Summon, summonActorId, sourceContext.SourceContextId, summonId);
            var runtimeHandle = sourceContext.SkillRuntimeHandle;
            if (_skillRuntimes.RetainChild(in runtimeHandle, in child, out var retainHandle))
            {
                _skillRuntimeRetainsBySummonActorId[summonActorId] = retainHandle;
                return true;
            }

            return false;
        }

        private void ReleaseSkillRuntime(int summonActorId, int summonId)
        {
            if (summonActorId <= 0) return;
            if (!_skillRuntimeRetainsBySummonActorId.TryGetValue(summonActorId, out var retainHandle)) return;
            _skillRuntimeRetainsBySummonActorId.Remove(summonActorId);

            try
            {
                _skillRuntimes?.ReleaseChild(in retainHandle);
            }
            catch (Exception ex)
            {
                Log.Exception(ex, $"[MobaSummonService] Release skill runtime retain failed (summonActorId={summonActorId}, summonId={summonId})");
            }
        }

        private void ReleaseAllSkillRuntimes()
        {
            if (_skillRuntimeRetainsBySummonActorId.Count == 0) return;

            foreach (var kv in _skillRuntimeRetainsBySummonActorId)
            {
                var summonActorId = kv.Key;
                var retainHandle = kv.Value;
                try
                {
                    _skillRuntimes?.ReleaseChild(in retainHandle);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[MobaSummonService] Release skill runtime retain failed during dispose (summonActorId={summonActorId})");
                }
            }

            _skillRuntimeRetainsBySummonActorId.Clear();
        }

        private void EndSpawnContext(in SummonSourceContext sourceContext, SummonDespawnReason reason)
        {
            EndSpawnContext(sourceContext.SourceContextId, reason);
        }

        private void EndSpawnContext(long sourceContextId, SummonDespawnReason reason)
        {
            if (sourceContextId == 0L) return;
            _executionContexts?.End(sourceContextId, (int)ToExecutionEndReason(reason), CurrentFrame);
        }

        private void CompensateFailedSpawn(
            in MobaActorSpawnResult spawnResult,
            int rootOwnerActorId,
            int summonActorId,
            int summonId,
            in SummonSourceContext createdSourceContext,
            long createdContextId)
        {
            var rollbackSpawnResult = spawnResult;
            var fallbackSourceContext = createdSourceContext;
            var trackedSourceContext = default(SummonSourceContext);
            var transaction = new MobaTemporaryEntitySpawnTransaction();
            transaction.Enlist("summon-actor-spawn", () => RollbackSummonActor(rollbackSpawnResult));
            transaction.Enlist("summon-context", () =>
            {
                var contextId = trackedSourceContext.SourceContextId != 0L
                    ? trackedSourceContext.SourceContextId
                    : fallbackSourceContext.SourceContextId != 0L
                        ? fallbackSourceContext.SourceContextId
                        : createdContextId;
                EndSpawnContext(contextId, SummonDespawnReason.SceneCleanup);
            });
            transaction.Enlist("summon-owner-tracking", () => UntrackSummon(rootOwnerActorId, summonActorId));
            transaction.Enlist("summon-source-context", () => trackedSourceContext = ConsumeSourceContext(summonActorId));
            transaction.Enlist("summon-skill-retain", () => ReleaseSkillRuntime(summonActorId, summonId));
            // A presentation spawn can already be queued when a later event or
            // lifecycle observer fails. Remove that unpublished entry together
            // with the authoritative actor so rollback cannot resurrect a dead
            // summon on the next snapshot flush.
            transaction.Enlist("summon-pending-spawn", () => _spawnSnapshots?.CancelPendingActorSpawn(summonActorId));
            transaction.Rollback();
        }

        private void RollbackSummonActor(MobaActorSpawnResult spawnResult)
        {
            if (_actorSpawn is IMobaActorSpawnTransactionService spawnTransactions)
            {
                spawnTransactions.Rollback(in spawnResult);
                return;
            }

            global::ActorEntity registered = null;
            try
            {
                new MobaActorSpawnRegistrar(_registry, _entities).Unregister(
                    spawnResult.ActorId,
                    out registered,
                    publishDespawn: false);
            }
            finally
            {
                ActorSpawnPipeline.DestroyBuiltEntity(registered ?? spawnResult.Entity);
            }
        }

        private void CompactTrackedSummons(int rootOwnerActorId, List<int> list)
        {
            if (list == null) return;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (IsTrackedSummon(list[i], 0)) continue;
                list.RemoveAt(i);
            }

            if (list.Count == 0 && rootOwnerActorId > 0)
            {
                _summonsByRootOwner.Remove(rootOwnerActorId);
            }
        }

        private int CountTrackedSummons(List<int> list, int summonId)
        {
            if (list == null || list.Count == 0) return 0;
            var count = 0;
            for (var i = 0; i < list.Count; i++)
            {
                if (IsTrackedSummon(list[i], summonId)) count++;
            }

            return count;
        }

        private int FindOldestTrackedSummon(List<int> list, int summonId)
        {
            if (list == null) return 0;
            for (var i = 0; i < list.Count; i++)
            {
                var actorId = list[i];
                if (IsTrackedSummon(actorId, summonId)) return actorId;
            }

            return 0;
        }

        private int FindNewestTrackedSummon(List<int> list, int summonId)
        {
            if (list == null) return 0;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var actorId = list[i];
                if (IsTrackedSummon(actorId, summonId)) return actorId;
            }

            return 0;
        }

        private bool IsTrackedSummon(int summonActorId, int summonId)
        {
            if (summonActorId <= 0 || _registry == null) return false;
            if (!_registry.TryGet(summonActorId, out var e) || e == null) return false;
            if (!e.hasSummonMeta || e.summonMeta == null) return false;
            return summonId <= 0 || e.summonMeta.SummonId == summonId;
        }

        private void PublishSummonEvent(MobaBoundTriggerEvent<SummonEventPayload> triggerEvent, int rootOwnerActorId, int ownerActorId, int summonActorId, int summonId, int reason, in SummonSourceContext sourceContext)
        {
            var eventBus = _eventBus;
            if (eventBus == null) return;

            var payload = new SummonEventPayload
            {
                SummonActorId = summonActorId,
                SummonId = summonId,
                OwnerActorId = ownerActorId,
                RootOwnerActorId = rootOwnerActorId,
                Reason = reason,
                SourceContext = sourceContext,
            };

            triggerEvent.PublishTypedThenObjectIfSubscribed(eventBus, in payload);
        }

        private SummonSourceContext CreateSpawnSourceContext(int casterActorId, int summonActorId, int summonId, in SummonSourceContext sourceContext, out long createdContextId)
        {
            createdContextId = 0L;
            var origin = sourceContext.TryGetOrigin(out var sourceOrigin)
                ? sourceOrigin.WithActors(casterActorId, summonActorId)
                : new MobaGameplayOrigin(
                    casterActorId,
                    summonActorId,
                    MobaExecutionKind.SummonSpawn,
                    summonId,
                    0,
                    0,
                    0,
                    0,
                    default);

            var parentContextId = origin.EffectiveParentContextId;
            if (_executionContexts == null)
            {
                throw new InvalidOperationException("Summon spawn requires MobaExecutionContextRegistry.");
            }

            var spawnNode = _executionContexts.Create(new MobaExecutionContextCreateRequest(
                MobaExecutionKind.SummonSpawn,
                summonId,
                casterActorId,
                summonActorId,
                parentContextId,
                origin.EffectiveRootContextId,
                origin.OwnerContextId,
                CurrentFrame));
            var spawnContextId = spawnNode.ContextId;
            createdContextId = spawnContextId;

            origin = MobaGameplayOriginBuilder.Create()
                .FromOrigin(in origin)
                .WithActors(casterActorId, summonActorId)
                .WithLifecycleNode(MobaExecutionKind.SummonSpawn, summonId, spawnContextId)
                .WithRootContext(origin.EffectiveRootContextId != 0L ? origin.EffectiveRootContextId : spawnContextId)
                .WithOwnerContext(origin.OwnerContextId != 0L ? origin.OwnerContextId : spawnContextId)
                .Build();

            return SummonSourceContextBuilder.Create()
                .WithActors(casterActorId, summonActorId)
                .WithSummonConfig(summonId)
                .WithSourceContext(spawnContextId)
                .WithRootContext(origin.EffectiveRootContextId)
                .WithOwnerContext(origin.OwnerContextId)
                .WithOrigin(in origin)
                .Build();
        }

        private void TryInitSkillLoadout(global::ActorEntity entity, IReadOnlyList<int> skillIds, IReadOnlyList<int> passiveSkillIds)
        {
            if (entity == null) return;

            var active = CreateActiveSkillRuntimes(skillIds);
            var passive = CreatePassiveSkillRuntimes(passiveSkillIds);

            // Summons do not represent a selectable hero loadout.
            if (entity.hasSkillLoadout) entity.ReplaceSkillLoadout(0, active, passive);
            else entity.AddSkillLoadout(0, active, passive);
        }

        private static AbilityKit.Demo.Moba.Components.ActiveSkillRuntime[] CreateActiveSkillRuntimes(IReadOnlyList<int> skillIds)
        {
            if (skillIds == null || skillIds.Count == 0) return Array.Empty<AbilityKit.Demo.Moba.Components.ActiveSkillRuntime>();
            var list = new List<AbilityKit.Demo.Moba.Components.ActiveSkillRuntime>(skillIds.Count);
            for (int i = 0; i < skillIds.Count; i++)
            {
                var id = skillIds[i];
                if (id <= 0) continue;
                list.Add(new AbilityKit.Demo.Moba.Components.ActiveSkillRuntime { SkillId = id, Level = 1, CooldownDurationMs = 0, CooldownEndTimeMs = 0L });
            }
            return list.Count == 0 ? Array.Empty<AbilityKit.Demo.Moba.Components.ActiveSkillRuntime>() : list.ToArray();
        }

        private static AbilityKit.Demo.Moba.Components.PassiveSkillRuntime[] CreatePassiveSkillRuntimes(IReadOnlyList<int> passiveSkillIds)
        {
            if (passiveSkillIds == null || passiveSkillIds.Count == 0) return Array.Empty<AbilityKit.Demo.Moba.Components.PassiveSkillRuntime>();
            var list = new List<AbilityKit.Demo.Moba.Components.PassiveSkillRuntime>(passiveSkillIds.Count);
            for (int i = 0; i < passiveSkillIds.Count; i++)
            {
                var id = passiveSkillIds[i];
                if (id <= 0) continue;
                list.Add(new AbilityKit.Demo.Moba.Components.PassiveSkillRuntime { PassiveSkillId = id, Level = 1, CooldownDurationMs = 0, CooldownEndTimeMs = 0L });
            }
            return list.Count == 0 ? Array.Empty<AbilityKit.Demo.Moba.Components.PassiveSkillRuntime>() : list.ToArray();
        }

        private static ActorDespawnReason ToActorDespawnReason(SummonDespawnReason reason)
        {
            switch (reason)
            {
                case SummonDespawnReason.Timeout:
                    return ActorDespawnReason.SummonTimeout;
                case SummonDespawnReason.OwnerDead:
                    return ActorDespawnReason.SummonOwnerDead;
                case SummonDespawnReason.ReplacedByLimit:
                    return ActorDespawnReason.SummonReplacedByLimit;
                case SummonDespawnReason.ManualRemove:
                    return ActorDespawnReason.SummonManualRemove;
                case SummonDespawnReason.Killed:
                    return ActorDespawnReason.SummonKilled;
                case SummonDespawnReason.SceneCleanup:
                    return ActorDespawnReason.SceneCleanup;
                case SummonDespawnReason.None:
                default:
                    return ActorDespawnReason.Unknown;
            }
        }

        private static MobaExecutionEndReason ToExecutionEndReason(SummonDespawnReason reason)
        {
            switch (reason)
            {
                case SummonDespawnReason.OwnerDead:
                case SummonDespawnReason.Killed:
                    return MobaExecutionEndReason.Dead;
                case SummonDespawnReason.ReplacedByLimit:
                    return MobaExecutionEndReason.Replaced;
                case SummonDespawnReason.SceneCleanup:
                    return MobaExecutionEndReason.Cancelled;
                case SummonDespawnReason.ManualRemove:
                    return MobaExecutionEndReason.Dispelled;
                case SummonDespawnReason.Timeout:
                case SummonDespawnReason.None:
                default:
                    return MobaExecutionEndReason.Completed;
            }
        }

        private int CurrentFrame
        {
            get
            {
                if (_frameTime != null) return _frameTime.Frame.Value;
                throw new InvalidOperationException("MobaSummonService requires IFrameTime for current frame.");
            }
        }

        private long NowMs()
        {
            if (_frameTime != null)
            {
                return (long)System.MathF.Round(_frameTime.Time * 1000f);
            }
            if (_clock != null)
            {
                return (long)System.MathF.Round(_clock.Time * 1000f);
            }
            throw new InvalidOperationException("MobaSummonService requires IFrameTime or IWorldClock for current time.");
        }

        internal static MobaBattleDiagnosticEventDraft CreateSummonSpawnedDraft(
            int summonActorId,
            int summonConfigId,
            in SummonSourceContext sourceContext)
        {
            sourceContext.TryGetOrigin(out var resolvedOrigin);
            var handle = sourceContext.SkillRuntimeHandle;
            var runtime = handle.IsValid
                ? new BattleDiagnosticRuntimeHandle(handle.RuntimeId, handle.Generation)
                : default;
            var rootContextId = resolvedOrigin.EffectiveRootContextId != 0L
                ? resolvedOrigin.EffectiveRootContextId
                : sourceContext.RootContextId;
            var contextId = sourceContext.SourceContextId != 0L
                ? sourceContext.SourceContextId
                : resolvedOrigin.ImmediateContextId;
            var summary = $"summonConfigId={summonConfigId}, summonActorId={summonActorId}";

            return new MobaBattleDiagnosticEventDraft(
                BattleDiagnosticEventKind.SummonSpawned,
                BattleDiagnosticEventChannel.TemporaryEntity,
                BattleDiagnosticEventOutcome.Succeeded,
                sourceContext.SourceActorId,
                summonActorId,
                summonConfigId,
                rootContextId,
                contextId,
                runtime,
                summary: summary,
                subjectObject: BattleDiagnosticRuntimeObjectReference.Create(
                    BattleDiagnosticRuntimeObjectKind.Summon,
                    summonActorId));
        }

        internal static MobaBattleDiagnosticEventDraft CreateSummonEndedDraft(
            int summonActorId,
            int summonConfigId,
            int despawnReason,
            in SummonSourceContext sourceContext)
        {
            sourceContext.TryGetOrigin(out var resolvedOrigin);
            var handle = sourceContext.SkillRuntimeHandle;
            var runtime = handle.IsValid
                ? new BattleDiagnosticRuntimeHandle(handle.RuntimeId, handle.Generation)
                : default;
            var rootContextId = resolvedOrigin.EffectiveRootContextId != 0L
                ? resolvedOrigin.EffectiveRootContextId
                : sourceContext.RootContextId;
            var contextId = sourceContext.SourceContextId != 0L
                ? sourceContext.SourceContextId
                : resolvedOrigin.ImmediateContextId;
            var summary = $"summonConfigId={summonConfigId}, summonActorId={summonActorId}, despawnReason={despawnReason}";

            return new MobaBattleDiagnosticEventDraft(
                BattleDiagnosticEventKind.SummonEnded,
                BattleDiagnosticEventChannel.TemporaryEntity,
                BattleDiagnosticEventOutcome.Succeeded,
                sourceContext.SourceActorId,
                summonActorId,
                summonConfigId,
                rootContextId,
                contextId,
                runtime,
                summary: summary,
                subjectObject: BattleDiagnosticRuntimeObjectReference.Create(
                    BattleDiagnosticRuntimeObjectKind.Summon,
                    summonActorId));
        }

        private void CollectSummonSpawned(
            int summonActorId,
            int summonConfigId,
            in SummonSourceContext sourceContext)
        {
            if (_eventCollector == null) return;
            if (!sourceContext.IsValid) return;

            try
            {
                var draft = CreateSummonSpawnedDraft(summonActorId, summonConfigId, in sourceContext);
                _eventCollector.TryCollect(in draft);
            }
            catch (Exception)
            {
                // 诊断提交失败不应影响召唤生成流程，静默吞掉异常。
            }
        }

        private void CollectSummonEnded(
            int summonActorId,
            int summonConfigId,
            int despawnReason,
            in SummonSourceContext sourceContext)
        {
            if (_eventCollector == null) return;
            if (!sourceContext.IsValid) return;

            try
            {
                var draft = CreateSummonEndedDraft(summonActorId, summonConfigId, despawnReason, in sourceContext);
                _eventCollector.TryCollect(in draft);
            }
            catch (Exception)
            {
                // 诊断提交失败不应影响召唤销毁流程，静默吞掉异常。
            }
        }

        public void Clear()
        {
            _queryBuffer.Clear();
            foreach (var pair in _sourceBySummonActorId)
            {
                _queryBuffer.Add(pair.Key);
            }

            for (var i = 0; i < _queryBuffer.Count; i++)
            {
                var summonActorId = _queryBuffer[i];
                var sourceContext = ConsumeSourceContext(summonActorId);
                ReleaseSkillRuntime(summonActorId, sourceContext.SummonConfigId);
                EndSpawnContext(in sourceContext, SummonDespawnReason.SceneCleanup);
            }

            _queryBuffer.Clear();
            _summonsByRootOwner.Clear();
            _rollbackOwnerLists.Clear();
            _sourceBySummonActorId.Clear();
            _requestResults.Clear();
            _nextRequestOrdinals.Clear();
            ReleaseAllSkillRuntimes();
            _lifecycle?.SetActive(MobaTemporaryEntityKind.Summon, 0, CurrentFrame);
        }

        public void Dispose()
        {
            if (_objectBootstrapRegistered)
            {
                _objectBootstrap?.Unregister(this);
                _objectBootstrapRegistered = false;
            }
            Clear();
        }
    }
}


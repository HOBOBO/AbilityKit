using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.Projectile;

namespace AbilityKit.Demo.Moba.Services.Projectile
{
    /// <summary>
    /// 区域事件的已发布名称和类型化绑定；兼容名称不新增派发通道。
    /// </summary>
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerEvent(MobaAreaTriggering.Prefix, typeof(AreaEventArgs), isPrefix: true)]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Delay, nameof(MobaAreaTriggering.Delay))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Spawn, nameof(MobaAreaTriggering.Spawn))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Enter, nameof(MobaAreaTriggering.Enter))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Cross, nameof(MobaAreaTriggering.Cross))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Exit, nameof(MobaAreaTriggering.Exit))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Tick, nameof(MobaAreaTriggering.Tick))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(MobaAreaTriggering.Expire, nameof(MobaAreaTriggering.Expire))]
    internal static partial class MobaAreaTriggering
    {
        internal const string Prefix = "area.";
        internal const string Delay = Prefix + "delay";
        internal const string Spawn = Prefix + "spawn";
        internal const string Enter = Prefix + "enter";
        internal const string Cross = Prefix + "cross";
        internal const string Exit = Prefix + "exit";
        internal const string Tick = Prefix + "tick";
        internal const string Stay = Prefix + "stay";
        internal const string Expire = Prefix + "expire";

    }

    public sealed class AreaEventArgs : IMobaActorContextProvider, IMobaOriginContextProvider, IMobaTriggerLineageContextProvider, IMobaContextSourceProvider, IMobaPersistentContextSourceProvider
    {
        public string EventId;
        public int AreaId;
        public int TemplateId;
        public int OwnerActorId;
        public int TargetActorId;
        public int Frame;
        public long SourceContextId;
        public long RootContextId;
        public long OwnerContextId;
        public MobaSkillCastRuntimeHandle SkillRuntimeHandle;
        public MobaExecutionKind ExecutionKind;

        public Vec3 Center;
        public Vec3 Forward;
        public float Radius;
        public ColliderId Collider;
        public int CrossingDirection;
        public bool HasResidenceSample;
        public float ResidenceMs;
        public float ResidenceRatio;

        public int CollisionLayerMask;
        public int MaxTargets;

        public object Raw;

        public bool TryGetSourceActorId(out int actorId)
        {
            actorId = OwnerActorId;
            return actorId > 0;
        }

        public bool TryGetTargetActorId(out int actorId)
        {
            actorId = TargetActorId;
            return actorId > 0;
        }

        public bool TryGetOrigin(out MobaGameplayOrigin origin)
        {
            var executionKind = ExecutionKind != MobaExecutionKind.None ? ExecutionKind : MobaExecutionKind.AreaSpawn;
            var sourceContextId = SourceContextId;
            var rootContextId = RootContextId != 0 ? RootContextId : sourceContextId;
            var ownerContextId = OwnerContextId != 0 ? OwnerContextId : sourceContextId;
            origin = new MobaGameplayOrigin(
                OwnerActorId,
                TargetActorId,
                executionKind,
                TemplateId,
                sourceContextId,
                sourceContextId,
                rootContextId,
                ownerContextId,
                SkillRuntimeHandle);
            return origin.IsValid;
        }

        public bool TryGetLineageContext(out MobaTriggerLineageContext lineageContext)
        {
            if (TryGetOrigin(out var origin) && origin.IsValid && origin.EffectiveParentContextId != 0L)
            {
                lineageContext = new MobaTriggerLineageContext(
                    EffectContextKind.Area,
                    origin.ImmediateKind,
                    origin.SourceActorId,
                    origin.TargetActorId,
                    origin.EffectiveParentContextId,
                    origin.EffectiveRootContextId,
                    origin.OwnerContextId,
                    origin.ImmediateConfigId);
                return lineageContext.SourceActorId > 0 && lineageContext.SourceContextId != 0;
            }

            var executionKind = ExecutionKind != MobaExecutionKind.None ? ExecutionKind : MobaExecutionKind.AreaSpawn;
            lineageContext = new MobaTriggerLineageContext(
                EffectContextKind.Area,
                executionKind,
                OwnerActorId,
                TargetActorId,
                SourceContextId,
                RootContextId != 0 ? RootContextId : SourceContextId,
                OwnerContextId != 0 ? OwnerContextId : SourceContextId,
                TemplateId);
            return OwnerActorId > 0 && SourceContextId != 0;
        }

        public bool TryGetContextSource(out MobaContextSourceView source)
        {
            if (TryGetLineageContext(out var lineageContext))
            {
                source = MobaContextSourceView.FromLineage(
                    in lineageContext,
                    MobaContextSourceResolveKind.DirectProvider,
                    MobaContextSourceBoundary.Snapshot,
                    skillRuntimeHandle: SkillRuntimeHandle,
                    runtimeKind: MobaRuntimeKindNames.Area,
                    runtimeConfigId: TemplateId);
                return source.IsValid;
            }

            source = default;
            return false;
        }

        public bool TryGetPersistentContextSource(out MobaPersistentContextSourceSnapshot snapshot)
        {
            if (TryGetContextSource(out var source))
            {
                snapshot = MobaPersistentContextSourceSnapshotFactory.FromContextSource(in source);
                return snapshot.HasExecutionSource;
            }

            snapshot = default;
            return false;
        }
    }
}

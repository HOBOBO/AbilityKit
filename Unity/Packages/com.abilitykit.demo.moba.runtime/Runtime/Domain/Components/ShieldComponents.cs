using System.Collections.Generic;
using AbilityKit.Deterministic;

namespace AbilityKit.Demo.Moba.Components
{
    public enum ShieldChangeKind
    {
        Added = 0,
        Refreshed = 1,
        Absorbed = 2,
        Depleted = 3,
        Expired = 4,
        Removed = 5,
        MemberJoined = 6,
        MemberLeft = 7,
        Transferred = 8,
        RollbackCorrection = 9,
        ActiveBaseline = 10,
    }

    public delegate void ShieldChangedHandler(in ShieldChangeEvent change);

    /// <summary>
    /// Commit-only shield fact. Consumers must rebuild from the snapshot when they
    /// receive an ActiveBaseline event; this value is not a mutable state handle.
    /// </summary>
    public readonly struct ShieldChangeEvent
    {
        public ShieldChangeEvent(long revision, ShieldChangeKind kind, int actorId, int instanceId,
            int poolId, int poolVersion, Fixed64 oldValue, Fixed64 newValue, int frame)
        {
            Revision = revision;
            Kind = kind;
            ActorId = actorId;
            InstanceId = instanceId;
            PoolId = poolId;
            PoolVersion = poolVersion;
            OldValue = oldValue;
            NewValue = newValue;
            Frame = frame;
        }

        public long Revision { get; }
        public ShieldChangeKind Kind { get; }
        public int ActorId { get; }
        public int InstanceId { get; }
        public int PoolId { get; }
        public int PoolVersion { get; }
        public Fixed64 OldValue { get; }
        public Fixed64 NewValue { get; }
        public int Frame { get; }
    }

    public readonly struct ShieldContainerView
    {
        public ShieldContainerView(int layerCount, int nextInstanceId, Fixed64 totalRemaining, bool dirty)
        {
            LayerCount = layerCount;
            NextInstanceId = nextInstanceId;
            TotalRemaining = totalRemaining;
            Dirty = dirty;
        }

        public int LayerCount { get; }
        public int NextInstanceId { get; }
        public Fixed64 TotalRemaining { get; }
        public bool Dirty { get; }
    }

    /// <summary>
    /// Read-only projection for UI, snapshots and diagnostics. It deliberately contains
    /// values, ids and versions only; no mutable layer, pool or member reference crosses
    /// the shield service boundary.
    /// </summary>
    public readonly struct ShieldPresentationSnapshot
    {
        public ShieldPresentationSnapshot(
            int actorId,
            Fixed64 totalPersonalValue,
            Fixed64 totalSharedValue,
            Fixed64 totalVisibleValue,
            Fixed64 visibleCapacity,
            int primaryShieldId,
            int primaryPoolId,
            int primaryPoolVersion,
            int layerCount,
            bool hasShared)
        {
            ActorId = actorId;
            TotalPersonalValue = totalPersonalValue;
            TotalSharedValue = totalSharedValue;
            TotalVisibleValue = totalVisibleValue;
            VisibleCapacity = visibleCapacity;
            PrimaryShieldId = primaryShieldId;
            PrimaryPoolId = primaryPoolId;
            PrimaryPoolVersion = primaryPoolVersion;
            LayerCount = layerCount;
            HasShared = hasShared;
        }

        public int ActorId { get; }
        public Fixed64 TotalPersonalValue { get; }
        public Fixed64 TotalSharedValue { get; }
        public Fixed64 TotalVisibleValue { get; }
        public Fixed64 VisibleCapacity { get; }
        public int PrimaryShieldId { get; }
        public int PrimaryPoolId { get; }
        public int PrimaryPoolVersion { get; }
        public int LayerCount { get; }
        public bool HasShared { get; }
        public bool HasShield => TotalVisibleValue > Fixed64.Zero;
    }

    public enum ShieldAllocationKind
    {
        PersonalLayer = 0,
        SharedTotalPool = 1,
        WeightedMemberQuota = 2,
        UnsupportedPolicy = 3,
    }

    /// <summary>
    /// Value-only explanation of one preview allocation. It is safe to pass to
    /// diagnostics and presentation because it contains no mutable shield object.
    /// </summary>
    public readonly struct ShieldAllocationResult
    {
        public ShieldAllocationResult(
            ShieldAllocationKind kind,
            ShieldSharePolicy policy,
            int instanceId,
            int poolId,
            int memberId,
            Fixed64 requestedValue,
            Fixed64 allocatedValue,
            Fixed64 remainingDamageAfter)
        {
            Kind = kind;
            Policy = policy;
            InstanceId = instanceId;
            PoolId = poolId;
            MemberId = memberId;
            RequestedValue = requestedValue;
            AllocatedValue = allocatedValue;
            RemainingDamageAfter = remainingDamageAfter;
        }

        public ShieldAllocationKind Kind { get; }
        public ShieldSharePolicy Policy { get; }
        public int InstanceId { get; }
        public int PoolId { get; }
        public int MemberId { get; }
        public Fixed64 RequestedValue { get; }
        public Fixed64 AllocatedValue { get; }
        public Fixed64 RemainingDamageAfter { get; }
    }

    // 2026-10-12：ShieldContainerComponent/SharedShieldPoolsComponent 两个 [Actor] 组件定义已删除
    // （Jenny 死后新增、从未生成 API、零消费者——护盾状态实际在 MobaShieldService）。
    // 护盾 ECS 化待重新规划后再以正确形态落地。

    public sealed class ShieldContainer
    {
        public List<ShieldLayer> Layers;
        public int NextInstanceId;
        public Fixed64 TotalRemaining;
        public bool Dirty;
    }

    /// <summary>
    /// 护盾数值字段（CurrentValue/MaxValue/InitialValue/AbsorbRatio/TransferRatio）为 Q32.32 定点，
    /// 参与伤害吸收的确定性算术；构造入口（配置 PlanAction）做单次 float 边界换算。
    /// </summary>
    public sealed class ShieldLayer
    {
        public int InstanceId;
        internal Fixed64 RetaliationDamage;
        internal int RetaliationSourceVersion;
        internal HashSet<long> RetaliatedAttackers;
        public int ShieldId;
        public int SourceActorId;
        public int OwnerActorId;
        public int TargetActorId;
        public long SourceContextId;
        public long RootContextId;
        public long OwnerContextId;

        public int SharedPoolId;
        public int SharedPoolMemberId;
        public bool UsesSharedPoolValue;

        public int TransferredFromActorId;
        public int TransferredToActorId;
        public int TransferredAtFrame;
        public Fixed64 TransferRatio;

        public Fixed64 CurrentValue;
        public Fixed64 MaxValue;
        public Fixed64 InitialValue;
        public Fixed64 AbsorbRatio;

        public int Priority;
        public int DamageTypeMask;
        public int StartFrame;
        public int ExpireFrame;
        public bool RemoveWhenDepleted;

        public ShieldStackingPolicy StackingPolicy;
        public ShieldConsumePolicy ConsumePolicy;
        public ShieldSharePolicy SharePolicy;
        public ShieldTransferPolicy TransferPolicy;
    }

    public sealed class SharedShieldPoolContainer
    {
        public Dictionary<int, SharedShieldPool> Pools;
        public int NextPoolId;
        public bool Dirty;
    }

    public sealed class SharedShieldPool
    {
        public int PoolId;
        public int ShieldId;
        public int SourceActorId;
        public int OwnerActorId;
        public long SourceContextId;
        public long RootContextId;
        public long OwnerContextId;

        public List<SharedShieldPoolMember> Members;
        public Fixed64 CurrentValue;
        public Fixed64 MaxValue;
        public Fixed64 InitialValue;
        public Fixed64 AbsorbRatio;
        public int Version;
        public int NextMemberId;

        public int Priority;
        public int DamageTypeMask;
        public int StartFrame;
        public int ExpireFrame;
        public bool RemoveWhenDepleted;

        public ShieldStackingPolicy StackingPolicy;
        public ShieldConsumePolicy ConsumePolicy;
        public ShieldSharePolicy SharePolicy;
        public ShieldTransferPolicy TransferPolicy;
    }

    public sealed class SharedShieldPoolMember
    {
        public int MemberId;
        public int ActorId;
        public Fixed64 Weight;
        public Fixed64 MaxConsumeValue;
        public Fixed64 ConsumedValue;
        public int JoinedFrame;
        public int LeftFrame;
        public bool Active;
    }

    /// <summary>只读的共享池摘要；余额只从 Pool 读取，成员绑定不复制余额。</summary>
    public readonly struct SharedShieldPoolView
    {
        public SharedShieldPoolView(int poolId, int shieldId, Fixed64 currentValue, Fixed64 maxValue,
            int version, int memberCount, int activeMemberCount, int startFrame, int expireFrame)
        {
            PoolId = poolId;
            ShieldId = shieldId;
            CurrentValue = currentValue;
            MaxValue = maxValue;
            Version = version;
            MemberCount = memberCount;
            ActiveMemberCount = activeMemberCount;
            StartFrame = startFrame;
            ExpireFrame = expireFrame;
        }

        public int PoolId { get; }
        public int ShieldId { get; }
        public Fixed64 CurrentValue { get; }
        public Fixed64 MaxValue { get; }
        public int Version { get; }
        public int MemberCount { get; }
        public int ActiveMemberCount { get; }
        public int StartFrame { get; }
        public int ExpireFrame { get; }
    }

    public enum ShieldStackingPolicy
    {
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("独立叠加")]
        Independent = 0,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("合并同护盾与来源")]
        MergeSameShieldAndSource = 1,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("刷新同护盾与来源")]
        RefreshSameShieldAndSource = 2,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("替换较低优先级")]
        ReplaceLowerPriority = 3,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("Merge same shield and original cast")]
        MergeSameShieldAndCast = 4,
    }

    public enum ShieldConsumePolicy
    {
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("优先级后按最早")]
        PriorityThenOldest = 0,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("优先级后按最新")]
        PriorityThenNewest = 1,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("最早优先")]
        OldestFirst = 2,
        [AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOption("最新优先")]
        NewestFirst = 3,
    }

    public enum ShieldSharePolicy
    {
        None = 0,
        SharedTotalPool = 1,
        WeightedMemberShare = 2,
        TargetPersonalThenShared = 3,
        LowestHpMemberFirst = 4,
    }

    public enum ShieldTransferPolicy
    {
        None = 0,
        MoveRemaining = 1,
        SplitRemaining = 2,
        CopySnapshot = 3,
        ReturnToOwnerOnExpire = 4,
    }
}

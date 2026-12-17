using System;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 零枚或单枚无命中直线弹体的独立物理值。宿主负责传输格式、完整名单和碰撞覆盖证明；
    /// 此类型不携带帧同步检查点、过滤器对象、通知或服务实例。
    /// </summary>
    public readonly struct ProjectileStraightFlightValues
    {
        /// <summary>
        /// 值所属的已完成物理刻。
        /// </summary>
        public readonly int Tick;
        /// <summary>
        /// 精确的下一弹体身份，空名单也必须保留。
        /// </summary>
        public readonly int NextId;
        /// <summary>
        /// 精确的下一过滤器身份；恢复时由目标世界重新绑定实例。
        /// </summary>
        public readonly int NextFilterKey;
        /// <summary>
        /// 空值明确表示完整空名单，不能用它表示未提供或不支持。
        /// </summary>
        public readonly ProjectileStraightFlightItem? Flight;

        /// <summary>
        /// 保存独立值；使用前仍须由物理所有者验证刻、范围和分配进度。
        /// </summary>
        public ProjectileStraightFlightValues(int tick, int nextId, int nextFilterKey, ProjectileStraightFlightItem? flight)
        { Tick = tick; NextId = nextId; NextFilterKey = nextFilterKey; Flight = flight; }
    }

    /// <summary>
    /// 尚未命中的直线弹体充分状态，固定点量以原始整数保存。
    /// 追踪、返回、碰撞结果、命中冷却和自定义过滤器数据不属于此契约。
    /// </summary>
    public readonly struct ProjectileStraightFlightItem
    {
        /// <summary>
        /// Id 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int Id;
        /// <summary>
        /// OwnerId 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// PositionX 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long PositionX;
        /// <summary>
        /// PositionY 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long PositionY;
        /// <summary>
        /// PositionZ 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long PositionZ;
        /// <summary>
        /// DirectionX 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long DirectionX;
        /// <summary>
        /// DirectionY 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long DirectionY;
        /// <summary>
        /// DirectionZ 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long DirectionZ;
        /// <summary>
        /// SpeedRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long SpeedRaw;
        /// <summary>
        /// LifetimeFramesLeft 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int LifetimeFramesLeft;
        /// <summary>
        /// DistanceLeftRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long DistanceLeftRaw;
        /// <summary>
        /// CollisionLayerMask 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int CollisionLayerMask;
        /// <summary>
        /// IgnoreCollider 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int IgnoreCollider;
        /// <summary>
        /// HitsRemaining 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int HitsRemaining;
        /// <summary>
        /// HitPolicyParam 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int HitPolicyParam;
        /// <summary>
        /// TickIntervalFrames 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int TickIntervalFrames;
        /// <summary>
        /// NextTickFrame 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int NextTickFrame;
        /// <summary>
        /// TemplateId 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int TemplateId;
        /// <summary>
        /// RootActorId 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int RootActorId;
        /// <summary>
        /// SpawnFrame 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int SpawnFrame;
        /// <summary>
        /// ReturnAfterFrames 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int ReturnAfterFrames;
        /// <summary>
        /// ReturnSpeedRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long ReturnSpeedRaw;
        /// <summary>
        /// ReturnStopDistanceRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long ReturnStopDistanceRaw;
        /// <summary>
        /// PatternSlotIndex 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int PatternSlotIndex;
        /// <summary>
        /// PatternSlotCount 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int PatternSlotCount;
        /// <summary>
        /// HalfExtentsX 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long HalfExtentsX;
        /// <summary>
        /// HalfExtentsY 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long HalfExtentsY;
        /// <summary>
        /// HalfExtentsZ 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long HalfExtentsZ;
        /// <summary>
        /// TrackingArcHeightRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcHeightRaw;
        /// <summary>
        /// TrackingArcDurationRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcDurationRaw;
        /// <summary>
        /// TrackingArcElapsedRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcElapsedRaw;
        /// <summary>
        /// TrackingArcStartYRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcStartYRaw;
        /// <summary>
        /// TrackingArcEndYRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcEndYRaw;
        /// <summary>
        /// TrackingArcDurationConfigured 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int TrackingArcDurationConfigured;
        /// <summary>
        /// BounceSearchRadiusRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long BounceSearchRadiusRaw;
        /// <summary>
        /// TrackingArcHeightPerUnitRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcHeightPerUnitRaw;
        /// <summary>
        /// TrackingArcBaseHeightRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long TrackingArcBaseHeightRaw;
        /// <summary>
        /// HitFilterKey 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int HitFilterKey;
        /// <summary>
        /// HitCooldownFrames 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int HitCooldownFrames;
        /// <summary>
        /// LastHitCollider 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int LastHitCollider;
        /// <summary>
        /// LastHitAllowedFrame 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly int LastHitAllowedFrame;
        /// <summary>
        /// SpawnPositionX 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long SpawnPositionX;
        /// <summary>
        /// SpawnPositionY 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long SpawnPositionY;
        /// <summary>
        /// SpawnPositionZ 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long SpawnPositionZ;
        /// <summary>
        /// DistanceTravelledRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long DistanceTravelledRaw;
        /// <summary>
        /// ElapsedSecondsRaw 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly long ElapsedSecondsRaw;
        /// <summary>
        /// HitIdentityPolicy 的原始物理值；不含运行时引用。
        /// </summary>
        public readonly ProjectileHitIdentityPolicy HitIdentityPolicy;

        /// <summary>
        /// 保存完整直线飞行值，不执行发射或推进。
        /// </summary>
        public ProjectileStraightFlightItem(int id,
            int ownerId,
            long positionX,
            long positionY,
            long positionZ,
            long directionX,
            long directionY,
            long directionZ,
            long speedRaw,
            int lifetimeFramesLeft,
            long distanceLeftRaw,
            int collisionLayerMask,
            int ignoreCollider,
            int hitsRemaining,
            int hitPolicyParam,
            int tickIntervalFrames,
            int nextTickFrame,
            int templateId,
            int rootActorId,
            int spawnFrame,
            int returnAfterFrames,
            long returnSpeedRaw,
            long returnStopDistanceRaw,
            int patternSlotIndex,
            int patternSlotCount,
            long halfExtentsX,
            long halfExtentsY,
            long halfExtentsZ,
            long trackingArcHeightRaw,
            long trackingArcDurationRaw,
            long trackingArcElapsedRaw,
            long trackingArcStartYRaw,
            long trackingArcEndYRaw,
            int trackingArcDurationConfigured,
            long bounceSearchRadiusRaw,
            long trackingArcHeightPerUnitRaw,
            long trackingArcBaseHeightRaw,
            int hitFilterKey,
            int hitCooldownFrames,
            int lastHitCollider,
            int lastHitAllowedFrame,
            long spawnPositionX,
            long spawnPositionY,
            long spawnPositionZ,
            long distanceTravelledRaw,
            long elapsedSecondsRaw,
            ProjectileHitIdentityPolicy hitIdentityPolicy)
        {
            Id = id;
            OwnerId = ownerId;
            PositionX = positionX;
            PositionY = positionY;
            PositionZ = positionZ;
            DirectionX = directionX;
            DirectionY = directionY;
            DirectionZ = directionZ;
            SpeedRaw = speedRaw;
            LifetimeFramesLeft = lifetimeFramesLeft;
            DistanceLeftRaw = distanceLeftRaw;
            CollisionLayerMask = collisionLayerMask;
            IgnoreCollider = ignoreCollider;
            HitsRemaining = hitsRemaining;
            HitPolicyParam = hitPolicyParam;
            TickIntervalFrames = tickIntervalFrames;
            NextTickFrame = nextTickFrame;
            TemplateId = templateId;
            RootActorId = rootActorId;
            SpawnFrame = spawnFrame;
            ReturnAfterFrames = returnAfterFrames;
            ReturnSpeedRaw = returnSpeedRaw;
            ReturnStopDistanceRaw = returnStopDistanceRaw;
            PatternSlotIndex = patternSlotIndex;
            PatternSlotCount = patternSlotCount;
            HalfExtentsX = halfExtentsX;
            HalfExtentsY = halfExtentsY;
            HalfExtentsZ = halfExtentsZ;
            TrackingArcHeightRaw = trackingArcHeightRaw;
            TrackingArcDurationRaw = trackingArcDurationRaw;
            TrackingArcElapsedRaw = trackingArcElapsedRaw;
            TrackingArcStartYRaw = trackingArcStartYRaw;
            TrackingArcEndYRaw = trackingArcEndYRaw;
            TrackingArcDurationConfigured = trackingArcDurationConfigured;
            BounceSearchRadiusRaw = bounceSearchRadiusRaw;
            TrackingArcHeightPerUnitRaw = trackingArcHeightPerUnitRaw;
            TrackingArcBaseHeightRaw = trackingArcBaseHeightRaw;
            HitFilterKey = hitFilterKey;
            HitCooldownFrames = hitCooldownFrames;
            LastHitCollider = lastHitCollider;
            LastHitAllowedFrame = lastHitAllowedFrame;
            SpawnPositionX = spawnPositionX;
            SpawnPositionY = spawnPositionY;
            SpawnPositionZ = spawnPositionZ;
            DistanceTravelledRaw = distanceTravelledRaw;
            ElapsedSecondsRaw = elapsedSecondsRaw;
            HitIdentityPolicy = hitIdentityPolicy;
        }

        internal static ProjectileStraightFlightItem Capture(in ProjectileWorldSnapshotItem item) => new(
                item.Id,
                item.OwnerId,
                item.PositionX,
                item.PositionY,
                item.PositionZ,
                item.DirectionX,
                item.DirectionY,
                item.DirectionZ,
                item.SpeedRaw,
                item.LifetimeFramesLeft,
                item.DistanceLeftRaw,
                item.CollisionLayerMask,
                item.IgnoreCollider,
                item.HitsRemaining,
                item.HitPolicyParam,
                item.TickIntervalFrames,
                item.NextTickFrame,
                item.TemplateId,
                item.RootActorId,
                item.SpawnFrame,
                item.ReturnAfterFrames,
                item.ReturnSpeedRaw,
                item.ReturnStopDistanceRaw,
                item.PatternSlotIndex,
                item.PatternSlotCount,
                item.HalfExtentsX,
                item.HalfExtentsY,
                item.HalfExtentsZ,
                item.TrackingArcHeightRaw,
                item.TrackingArcDurationRaw,
                item.TrackingArcElapsedRaw,
                item.TrackingArcStartYRaw,
                item.TrackingArcEndYRaw,
                item.TrackingArcDurationConfigured,
                item.BounceSearchRadiusRaw,
                item.TrackingArcHeightPerUnitRaw,
                item.TrackingArcBaseHeightRaw,
                item.HitFilterKey,
                item.HitCooldownFrames,
                item.LastHitCollider,
                item.LastHitAllowedFrame,
                item.SpawnPositionX,
                item.SpawnPositionY,
                item.SpawnPositionZ,
                item.DistanceTravelledRaw,
                item.ElapsedSecondsRaw,
                item.HitIdentityPolicy);

        internal ProjectileWorldSnapshotItem ToPhysicalState() => new(
                id: Id,
                ownerId: OwnerId,
                positionX: PositionX,
                positionY: PositionY,
                positionZ: PositionZ,
                directionX: DirectionX,
                directionY: DirectionY,
                directionZ: DirectionZ,
                speedRaw: SpeedRaw,
                lifetimeFramesLeft: LifetimeFramesLeft,
                distanceLeftRaw: DistanceLeftRaw,
                collisionLayerMask: CollisionLayerMask,
                ignoreCollider: IgnoreCollider,
                halfExtentsX: HalfExtentsX,
                halfExtentsY: HalfExtentsY,
                halfExtentsZ: HalfExtentsZ,
                hitsRemaining: HitsRemaining,
                hitPolicyKind: ProjectileHitPolicyKind.ExitOnHit,
                hitPolicyParam: HitPolicyParam,
                tickIntervalFrames: TickIntervalFrames,
                nextTickFrame: NextTickFrame,
                templateId: TemplateId,
                launcherActorId: 0,
                rootActorId: RootActorId,
                spawnFrame: SpawnFrame,
                returnAfterFrames: ReturnAfterFrames,
                returnSpeedRaw: ReturnSpeedRaw,
                returnStopDistanceRaw: ReturnStopDistanceRaw,
                isReturning: 0,
                isSuspended: 0,
                patternSlotIndex: PatternSlotIndex,
                patternSlotCount: PatternSlotCount,
                trackingTargetActorId: 0,
                trackingArcHeightRaw: TrackingArcHeightRaw,
                trackingArcDurationRaw: TrackingArcDurationRaw,
                trackingArcElapsedRaw: TrackingArcElapsedRaw,
                trackingArcStartYRaw: TrackingArcStartYRaw,
                trackingArcEndYRaw: TrackingArcEndYRaw,
                trackingArcDurationConfigured: TrackingArcDurationConfigured,
                bounceSearchRadiusRaw: BounceSearchRadiusRaw,
                trackingArcHeightPerUnitRaw: TrackingArcHeightPerUnitRaw,
                trackingArcBaseHeightRaw: TrackingArcBaseHeightRaw,
                hitFilterKey: HitFilterKey,
                hitCooldownFrames: HitCooldownFrames,
                lastHitCollider: LastHitCollider,
                lastHitAllowedFrame: LastHitAllowedFrame,
                spawnPositionX: SpawnPositionX,
                spawnPositionY: SpawnPositionY,
                spawnPositionZ: SpawnPositionZ,
                distanceTravelledRaw: DistanceTravelledRaw,
                elapsedSecondsRaw: ElapsedSecondsRaw,
                hitIdentityPolicy: HitIdentityPolicy,
                hitActorIds: Array.Empty<int>(),
                returnHitActorIds: Array.Empty<int>());
    }

    /// <summary>
    /// 实现投射物服务的本地直线飞行值与截面之间的转换，不导入或推进世界。
    /// </summary>
    public sealed partial class ProjectileService
    {
        /// <summary>
        /// 从已验证的本地截面提取有界独立值；不导出帧同步检查点。
        /// 不覆盖的物理状态明确拒绝，不通过丢字段转换为受支持的直线飞行。
        /// </summary>
        public static ProjectileStraightFlightValues ExportStraightFlightValues(LocalFlightCut cut,
            FrameIndex frame, int isolatedCollisionMask, int ownerColliderId = 0)
        {
            if (cut == null || cut.FirstHit) throw new InvalidOperationException("直线飞行值不覆盖首次命中截面。");
            ValidateLocalFlightState(in cut.State, frame, isolatedCollisionMask, ownerColliderId);
            ProjectileStraightFlightItem? flight = null;
            if (cut.ActiveId.HasValue)
            {
                var item = cut.State.Items[0];
                if (item.ReturnAfterFrames != 0 || item.ArrivedFrame != -1 ||
                    (item.HitFilterSnapshot != null && item.HitFilterSnapshot.Length != 0))
                    throw new InvalidOperationException("直线飞行值不覆盖返回、追踪、命中或过滤器扩展状态。");
                flight = ProjectileStraightFlightItem.Capture(in item);
            }
            return new ProjectileStraightFlightValues(frame.Value, cut.State.NextId, cut.State.NextHitFilterKey, flight);
        }

        /// <summary>
        /// 验证独立值并建立原恢复入口接受的本地截面，不修改任何世界。
        /// 过滤器键仅为身份；恢复时仍须提供候选自己的过滤器实例。
        /// </summary>
        public static LocalFlightCut ReadStraightFlightValues(in ProjectileStraightFlightValues values,
            FrameIndex frame, int isolatedCollisionMask, int ownerColliderId = 0)
        {
            if (values.Tick != frame.Value)
                throw new InvalidOperationException("直线飞行值不匹配权威刻。");
            var items = values.Flight is { } flight ? new[] { flight.ToPhysicalState() } : Array.Empty<ProjectileWorldSnapshotItem>();
            var state = new ProjectileWorldSnapshotPayload(18, frame, values.NextId, items, values.NextFilterKey);
            ValidateLocalFlightState(in state, frame, isolatedCollisionMask, ownerColliderId);
            if (values.Flight is { } active &&
                (active.TemplateId <= 0 || active.HalfExtentsX < 0 || active.HalfExtentsY < 0 || active.HalfExtentsZ < 0 ||
                 active.ElapsedSecondsRaw < 0 || active.DistanceTravelledRaw < 0 || active.TickIntervalFrames < 0 ||
                 active.PatternSlotCount < 0 || active.PatternSlotIndex < 0 ||
                 (active.PatternSlotCount > 0 && active.PatternSlotIndex >= active.PatternSlotCount)))
                throw new InvalidOperationException("直线飞行值含有无效的形状、时间或模式槽位。");
            return new LocalFlightCut(in state, firstHit: false);
        }
    }
}

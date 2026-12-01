using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    public enum ProjectileMaxDistanceResponse { Exit = 0, SuspendAtDestination = 1, ReturnToSource = 2 }

    public enum ProjectileHitIdentityPolicy
    {
        Collider = 0,
        /// <summary>Accept each resolved actor at most once during this projectile's lifetime.</summary>
        OncePerActor = 1,
        /// <summary>Each resolved actor can be contacted once outbound and once returning.</summary>
        OncePerActorPerLeg = 2,
    }

    public enum ProjectileHitPolicyKind
    {
        ExitOnHit = 0,
        Pierce = 1,
        /// <summary>Retarget after each hit until the configured maximum number of hit targets is reached.</summary>
        Bounce = 2,
    }

    /// <summary>
    /// 保存一次投射物发射的输入与策略描述，不持有已经出生的弹体状态。
    /// </summary>
    /// <remarks>
    /// 派生副本沿用公开构造的取值修正规则，策略与过滤器引用不克隆。
    /// </remarks>
    public readonly struct ProjectileSpawnParams
    {
        public readonly int OwnerId;
        public readonly int TemplateId;
        public readonly int LauncherActorId;
        public readonly int RootActorId;
        public readonly int SpawnFrame;

        public readonly Vec3 Position;
        public readonly Vec3 Direction;
        public readonly float Speed;
        public readonly int TrackingTargetActorId;
        public readonly float TrackingArcHeight;
        public readonly float TrackingArcHeightPerUnit;
        public readonly float TrackingArcDurationSeconds;
        public readonly float BounceSearchRadius;

        public readonly int ReturnAfterFrames;
        public readonly float ReturnSpeed;
        public readonly float ReturnStopDistance;

        public readonly int LifetimeFrames;
        public readonly float MaxDistance;
        public readonly ProjectileMaxDistanceResponse MaxDistanceResponse;

        public readonly int CollisionLayerMask;
        public readonly ColliderId IgnoreCollider;
        public readonly Vec3 CollisionHalfExtents;

        public readonly IProjectileHitPolicy HitPolicy;
        public readonly int HitsRemaining;

        public readonly ProjectileHitPolicyKind HitPolicyKind;
        /// <summary>
        /// 对弹射表示最多命中的不同目标数（包含首个目标），对穿透表示最大命中次数。
        /// </summary>
        public readonly int HitPolicyParam;

        public readonly int TickIntervalFrames;

        public readonly IProjectileHitFilter HitFilter;
        /// <summary>
        /// 可选的稳定标识，用于在另一世界导入时重新解析过滤器。
        /// </summary>
        public readonly int HitFilterKey;
        public readonly int HitCooldownFrames;
        public readonly ProjectileHitIdentityPolicy HitIdentityPolicy;

        public readonly bool StartSuspended;
        public readonly int PatternSlotIndex;
        public readonly int PatternSlotCount;

        /// <summary>
        /// 创建发射参数，将负弧参数、负弹射搜索半径及负碰撞半尺寸分量修正为零，
        /// 并将槽位索引下限设为零、槽位数下限设为一；不归一化方向。
        /// </summary>
        public ProjectileSpawnParams(
            int ownerId,
            int templateId,
            int launcherActorId,
            int rootActorId,
            int spawnFrame,
            in Vec3 position,
            in Vec3 direction,
            float speed,
            int returnAfterFrames,
            float returnSpeed,
            float returnStopDistance,
            int lifetimeFrames,
            float maxDistance,
            int collisionLayerMask,
            ColliderId ignoreCollider,
            IProjectileHitPolicy hitPolicy = null,
            int hitsRemaining = 1,
            ProjectileHitPolicyKind hitPolicyKind = ProjectileHitPolicyKind.ExitOnHit,
            int hitPolicyParam = 0,
            int tickIntervalFrames = 0,
            IProjectileHitFilter hitFilter = null,
            int hitCooldownFrames = 0,
            bool startSuspended = false,
            int patternSlotIndex = 0,
            int patternSlotCount = 1,
            int trackingTargetActorId = 0,
            Vec3 collisionHalfExtents = default,
            float trackingArcHeight = 0f,
            float trackingArcDurationSeconds = 0f,
            float bounceSearchRadius = 0f,
            float trackingArcHeightPerUnit = 0f,
            int hitFilterKey = 0,
            ProjectileHitIdentityPolicy hitIdentityPolicy = ProjectileHitIdentityPolicy.Collider,
            ProjectileMaxDistanceResponse maxDistanceResponse = ProjectileMaxDistanceResponse.Exit)
        {
            OwnerId = ownerId;
            TemplateId = templateId;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            SpawnFrame = spawnFrame;
            Position = position;
            Direction = direction;
            Speed = speed;
            TrackingTargetActorId = trackingTargetActorId;
            TrackingArcHeight = MathUtil.Max(0f, trackingArcHeight);
            TrackingArcHeightPerUnit = MathUtil.Max(0f, trackingArcHeightPerUnit);
            TrackingArcDurationSeconds = MathUtil.Max(0f, trackingArcDurationSeconds);
            BounceSearchRadius = MathUtil.Max(0f, bounceSearchRadius);
            ReturnAfterFrames = returnAfterFrames;
            ReturnSpeed = returnSpeed;
            ReturnStopDistance = returnStopDistance;
            LifetimeFrames = lifetimeFrames;
            MaxDistance = maxDistance;
            MaxDistanceResponse = maxDistanceResponse;
            CollisionLayerMask = collisionLayerMask;
            IgnoreCollider = ignoreCollider;
            CollisionHalfExtents = new Vec3(
                MathUtil.Max(0f, collisionHalfExtents.X),
                MathUtil.Max(0f, collisionHalfExtents.Y),
                MathUtil.Max(0f, collisionHalfExtents.Z));

            HitPolicy = hitPolicy;
            HitsRemaining = hitsRemaining;

            HitPolicyKind = hitPolicyKind;
            HitPolicyParam = hitPolicyParam;

            TickIntervalFrames = tickIntervalFrames;

            HitFilter = hitFilter;
            HitFilterKey = hitFilterKey;
            HitCooldownFrames = hitCooldownFrames;
            HitIdentityPolicy = hitIdentityPolicy;

            StartSuspended = startSuspended;
            PatternSlotIndex = patternSlotIndex < 0 ? 0 : patternSlotIndex;
            PatternSlotCount = patternSlotCount <= 0 ? 1 : patternSlotCount;
        }

        /// <summary>
        /// 按已校验的调度快照恢复纯值并绑定外部解析的过滤器，不执行公开构造的取值修正。
        /// </summary>
        internal ProjectileSpawnParams(in ProjectileScheduledSpawnSnapshot s, IProjectileHitFilter filter, int filterKey)
        {
            OwnerId = s.OwnerId;
            TemplateId = s.TemplateId;
            LauncherActorId = s.LauncherActorId;
            RootActorId = s.RootActorId;
            SpawnFrame = s.SpawnFrame;
            Position = new Vec3(s.PositionX, s.PositionY, s.PositionZ);
            Direction = new Vec3(s.DirectionX, s.DirectionY, s.DirectionZ);
            Speed = s.Speed;
            TrackingTargetActorId = s.TrackingTargetActorId;
            TrackingArcHeight = s.TrackingArcHeight;
            TrackingArcHeightPerUnit = s.TrackingArcHeightPerUnit;
            TrackingArcDurationSeconds = s.TrackingArcDurationSeconds;
            BounceSearchRadius = s.BounceSearchRadius;
            ReturnAfterFrames = s.ReturnAfterFrames;
            ReturnSpeed = s.ReturnSpeed;
            ReturnStopDistance = s.ReturnStopDistance;
            LifetimeFrames = s.LifetimeFrames;
            MaxDistance = s.MaxDistance;
            MaxDistanceResponse = s.MaxDistanceResponse;
            CollisionLayerMask = s.CollisionLayerMask;
            IgnoreCollider = new ColliderId(s.IgnoreCollider);
            CollisionHalfExtents = new Vec3(s.CollisionHalfExtentsX, s.CollisionHalfExtentsY, s.CollisionHalfExtentsZ);
            HitPolicy = null;
            HitsRemaining = s.HitsRemaining;
            HitPolicyKind = s.HitPolicyKind;
            HitPolicyParam = s.HitPolicyParam;
            TickIntervalFrames = s.TickIntervalFrames;
            HitFilter = filter;
            HitFilterKey = filterKey;
            HitCooldownFrames = s.HitCooldownFrames;
            HitIdentityPolicy = s.HitIdentityPolicy;
            StartSuspended = s.StartSuspended;
            PatternSlotIndex = s.PatternSlotIndex;
            PatternSlotCount = s.PatternSlotCount;
        }

        /// <summary>
        /// 返回替换初始方向后的参数，不归一化方向。
        /// </summary>
        public ProjectileSpawnParams WithDirection(in Vec3 direction) => CopyWith(direction: direction);

        /// <summary>
        /// 返回替换跟踪弧高度和持续秒数后的参数；省略时长时将其重置为零。
        /// </summary>
        public ProjectileSpawnParams WithTrackingArc(float arcHeight, float durationSeconds = 0f) =>
            CopyWith(trackingArcHeight: arcHeight, trackingArcDurationSeconds: durationSeconds);

        /// <summary>
        /// 返回替换单位平面距离的附加弧高后的参数；该值在每段跟踪开始时使用。
        /// </summary>
        public ProjectileSpawnParams WithTrackingArcHeightPerUnit(float heightPerUnit) =>
            CopyWith(trackingArcHeightPerUnit: heightPerUnit);

        /// <summary>
        /// 返回替换初始速度后的参数，不改变返程速度。
        /// </summary>
        public ProjectileSpawnParams WithSpeed(float speed) => CopyWith(speed: speed);

        /// <summary>
        /// 返回替换存活帧数后的参数，不改变最大飞行距离。
        /// </summary>
        public ProjectileSpawnParams WithLifetimeFrames(int lifetimeFrames) => CopyWith(lifetimeFrames: lifetimeFrames);

        /// <summary>
        /// 返回替换命中策略参数后的参数，并清除原策略实例，使运行时可按描述重建策略。
        /// </summary>
        public ProjectileSpawnParams WithHitPolicyParam(int hitPolicyParam) =>
            CopyWith(hitPolicyParam: hitPolicyParam, clearHitPolicy: true);

        /// <summary>
        /// 返回替换出生位置后的参数，不改变初始方向。
        /// </summary>
        public ProjectileSpawnParams WithPosition(in Vec3 position) => CopyWith(position: position);

        /// <summary>
        /// 返回替换发射槽位后的参数；负索引修正为零，非正槽位数修正为一。
        /// </summary>
        public ProjectileSpawnParams WithPatternSlot(int slotIndex, int slotCount) =>
            CopyWith(patternSlotIndex: slotIndex, patternSlotCount: slotCount);

        /// <summary>
        /// 返回替换出生帧后的参数，不改变存活帧数。
        /// </summary>
        public ProjectileSpawnParams WithSpawnFrame(int spawnFrame) => CopyWith(spawnFrame: spawnFrame);

        /*
         * 所有派生副本沿用公开构造的修正规则（包括从 default 派生的情况）。
         * 调度快照的精确恢复使用独立构造，不经过这里。
         */
        private ProjectileSpawnParams CopyWith(
            int? spawnFrame = null,
            Vec3? position = null,
            Vec3? direction = null,
            float? speed = null,
            int? lifetimeFrames = null,
            int? hitPolicyParam = null,
            bool clearHitPolicy = false,
            int? patternSlotIndex = null,
            int? patternSlotCount = null,
            float? trackingArcHeight = null,
            float? trackingArcDurationSeconds = null,
            float? trackingArcHeightPerUnit = null)
        {
            return new ProjectileSpawnParams(
                ownerId: OwnerId,
                templateId: TemplateId,
                launcherActorId: LauncherActorId,
                rootActorId: RootActorId,
                spawnFrame: spawnFrame ?? SpawnFrame,
                position: position ?? Position,
                direction: direction ?? Direction,
                speed: speed ?? Speed,
                returnAfterFrames: ReturnAfterFrames,
                returnSpeed: ReturnSpeed,
                returnStopDistance: ReturnStopDistance,
                lifetimeFrames: lifetimeFrames ?? LifetimeFrames,
                maxDistance: MaxDistance,
                collisionLayerMask: CollisionLayerMask,
                ignoreCollider: IgnoreCollider,
                hitPolicy: clearHitPolicy ? null : HitPolicy,
                hitsRemaining: HitsRemaining,
                hitPolicyKind: HitPolicyKind,
                hitPolicyParam: hitPolicyParam ?? HitPolicyParam,
                tickIntervalFrames: TickIntervalFrames,
                hitFilter: HitFilter,
                hitCooldownFrames: HitCooldownFrames,
                startSuspended: StartSuspended,
                patternSlotIndex: patternSlotIndex ?? PatternSlotIndex,
                patternSlotCount: patternSlotCount ?? PatternSlotCount,
                trackingTargetActorId: TrackingTargetActorId,
                collisionHalfExtents: CollisionHalfExtents,
                trackingArcHeight: trackingArcHeight ?? TrackingArcHeight,
                trackingArcDurationSeconds: trackingArcDurationSeconds ?? TrackingArcDurationSeconds,
                bounceSearchRadius: BounceSearchRadius,
                trackingArcHeightPerUnit: trackingArcHeightPerUnit ?? TrackingArcHeightPerUnit,
                hitFilterKey: HitFilterKey,
                hitIdentityPolicy: HitIdentityPolicy,
                maxDistanceResponse: MaxDistanceResponse);
        }
    }
}

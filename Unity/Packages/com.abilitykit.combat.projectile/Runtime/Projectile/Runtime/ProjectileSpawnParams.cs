using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 定义出程距离预算耗尽时，世界对弹体执行的状态转换。
    /// </summary>
    public enum ProjectileMaxDistanceResponse
    {
        /// <summary>
        /// 移除弹体，并以距离耗尽为原因记录退出。
        /// </summary>
        Exit = 0,

        /// <summary>
        /// 保留弹体，在落点暂停并记录到达事件。
        /// </summary>
        SuspendAtDestination = 1,

        /// <summary>
        /// 记录出程到达帧，并切换为返程，不发出到达事件。
        /// </summary>
        ReturnToSource = 2
    }

    /// <summary>
    /// 决定是否在碰撞体过滤之外，按角色身份记录已接受的命中。
    /// </summary>
    public enum ProjectileHitIdentityPolicy
    {
        /// <summary>
        /// 不额外按角色去重；弹射策略仍维护自己的角色命中历史。
        /// </summary>
        Collider = 0,
        /// <summary>
        /// 整段生命周期内，同一个可解析的角色至多接受一次命中。
        /// </summary>
        OncePerActor = 1,
        /// <summary>
        /// 分别记录出程与返程命中的角色，同一角色每一程至多接受一次命中。
        /// </summary>
        OncePerActorPerLeg = 2,
    }

    /// <summary>
    /// 用于创建内置或已注册命中策略的标识，也是回滚恢复时重建策略的依据。
    /// </summary>
    public enum ProjectileHitPolicyKind
    {
        /// <summary>
        /// 接受一次命中即退出。
        /// </summary>
        ExitOnHit = 0,
        /// <summary>
        /// 允许继续推进，直到穿透命中预算用尽。
        /// </summary>
        Pierce = 1,
        /// <summary>
        /// 命中后可重新选择未命中的目标，直到命中预算耗尽或无法续接目标。
        /// </summary>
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
        /// <summary>
        /// 所属方标识，传给命中过滤器和弹射选目标逻辑。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 发射使用的投射物模板标识，用于事件和状态关联。
        /// </summary>
        public readonly int TemplateId;
        /// <summary>
        /// 直接发射角色的标识，返程优先查询该角色。
        /// </summary>
        public readonly int LauncherActorId;
        /// <summary>
        /// 发射链根角色的标识，直接发射者不可用时可作为返程目标。
        /// </summary>
        public readonly int RootActorId;
        /// <summary>
        /// 出生帧，用于计算定时返程和命中帧差。
        /// </summary>
        public readonly int SpawnFrame;

        /// <summary>
        /// 弹体的出生世界位置，生成时转换到定点运动状态。
        /// </summary>
        public readonly Vec3 Position;
        /// <summary>
        /// 初始运动方向，生成时按给定分量转为定点，不额外归一化。
        /// </summary>
        public readonly Vec3 Direction;
        /// <summary>
        /// 基础推进速度；返程速度未设为正值时仍沿用此值。
        /// </summary>
        public readonly float Speed;
        /// <summary>
        /// 正值指定追踪角色；返程逻辑优先于此追踪目标。
        /// </summary>
        public readonly int TrackingTargetActorId;
        /// <summary>
        /// 追踪弧线的基础弧高，公开构造将负值修正为零。
        /// </summary>
        public readonly float TrackingArcHeight;
        /// <summary>
        /// 追踪弧高随段起点到目标的水平距离增加的系数。
        /// </summary>
        public readonly float TrackingArcHeightPerUnit;
        /// <summary>
        /// 正值指定追踪弧时长；未指定时按水平距离和速度推导。
        /// </summary>
        public readonly float TrackingArcDurationSeconds;
        /// <summary>
        /// 弹射换目标时交给目标提供者的搜索半径。
        /// </summary>
        public readonly float BounceSearchRadius;

        /// <summary>
        /// 相对出生帧的定时返程阈值；非正值关闭，不能和距离返程并用。
        /// </summary>
        public readonly int ReturnAfterFrames;
        /// <summary>
        /// 正值指定返程推进速度；非正值沿用基础速度。
        /// </summary>
        public readonly float ReturnSpeed;
        /// <summary>
        /// 返程停靠距离；非负时检查到达，负值跳过该检查。
        /// </summary>
        public readonly float ReturnStopDistance;

        /// <summary>
        /// 存活帧预算；非正值在生成时转换为最大整数预算。
        /// </summary>
        public readonly int LifetimeFrames;
        /// <summary>
        /// 出程距离预算；普通退出模式下，仅正值启用距离限制。
        /// </summary>
        public readonly float MaxDistance;
        /// <summary>
        /// 出程耗尽后的处理方式；到点暂停和距离返程要求正的有限预算。
        /// </summary>
        public readonly ProjectileMaxDistanceResponse MaxDistanceResponse;

        /// <summary>
        /// 碰撞查询使用的层掩码。
        /// </summary>
        public readonly int CollisionLayerMask;
        /// <summary>
        /// 每次扫掠预先排除的碰撞体；零值不指定排除项。
        /// </summary>
        public readonly ColliderId IgnoreCollider;
        /// <summary>
        /// 碰撞盒的半尺寸；全零时使用射线扫掠。
        /// </summary>
        public readonly Vec3 CollisionHalfExtents;

        /// <summary>
        /// 可选的策略实例，优先于按种类和参数创建的策略。
        /// </summary>
        public readonly IProjectileHitPolicy HitPolicy;
        /// <summary>
        /// 生成时的剩余命中预算；默认弹射策略可用配置预算替换历史默认值一。
        /// </summary>
        public readonly int HitsRemaining;

        /// <summary>
        /// 策略种类，用于默认策略构造、弹射分支和回滚恢复。
        /// </summary>
        public readonly ProjectileHitPolicyKind HitPolicyKind;
        /// <summary>
        /// 对弹射表示最多命中的不同目标数（包含首个目标），对穿透表示最大命中次数。
        /// </summary>
        public readonly int HitPolicyParam;

        /// <summary>
        /// 周期通知的帧间隔；非正值关闭周期通知。
        /// </summary>
        public readonly int TickIntervalFrames;

        /// <summary>
        /// 可选的命中过滤器，未直接提供时按键解析或使用默认过滤器。
        /// </summary>
        public readonly IProjectileHitFilter HitFilter;
        /// <summary>
        /// 可选的稳定标识，用于在另一世界导入时重新解析过滤器。
        /// </summary>
        public readonly int HitFilterKey;
        /// <summary>
        /// 同一最近命中碰撞体再次允许命中的等待帧数；非正值关闭。
        /// </summary>
        public readonly int HitCooldownFrames;
        /// <summary>
        /// 命中角色去重方式；启用按角色去重时世界必须配置身份提供者。
        /// </summary>
        public readonly ProjectileHitIdentityPolicy HitIdentityPolicy;

        /// <summary>
        /// 生成后是否先保持暂停，等待外部恢复运动。
        /// </summary>
        public readonly bool StartSuspended;
        /// <summary>
        /// 发射阵型中的槽位索引，公开构造将负值修正为零。
        /// </summary>
        public readonly int PatternSlotIndex;
        /// <summary>
        /// 发射阵型的槽位总数，公开构造将非正值修正为一。
        /// </summary>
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

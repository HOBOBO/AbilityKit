using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 活动弹体的阶段采样，不包含碰撞预测或通知队列。
    /// </summary>
    public readonly struct ProjectileStageState
    {
        internal ProjectileStageState(Projectile projectile)
        {
            Id = projectile.Id;
            TemplateId = projectile.TemplateId;
            OwnerActorId = projectile.OwnerId;
            SpawnFrame = projectile.SpawnFrame;
            IsSuspended = projectile.IsSuspended;
            AwaitsArrival = projectile.ArrivedFrame < 0 && !projectile.IsReturning &&
                projectile.DistanceLeft.RawValue > 0 && projectile.MaxDistanceResponse == ProjectileMaxDistanceResponse.SuspendAtDestination;
            NextTickFrame = projectile.TickIntervalFrames > 0 ? projectile.NextTickFrame : (int?)null;
        }

        /// <summary>
        /// 当前活动弹体的实例标识。
        /// </summary>
        public ProjectileId Id { get; }
        /// <summary>
        /// 弹体创建时的模板标识。
        /// </summary>
        public int TemplateId { get; }
        /// <summary>
        /// 弹体当前的持有角色标识。
        /// </summary>
        public int OwnerActorId { get; }
        /// <summary>
        /// 弹体进入模拟的帧。
        /// </summary>
        public int SpawnFrame { get; }
        /// <summary>
        /// 是否暂停移动模拟；周期 Tick 仍可触发。
        /// </summary>
        public bool IsSuspended { get; }
        /// <summary>
        /// 是否尚有未消费的到达阶段，不预测其是否会发生。
        /// </summary>
        public bool AwaitsArrival { get; }
        /// <summary>
        /// 已启用周期 Tick 时的下次检查帧。
        /// </summary>
        public int? NextTickFrame { get; }
    }

    /// <summary>
    /// 活动区域的阶段采样，进入及穿越共用同一消费标记。
    /// </summary>
    public readonly struct AreaStageState
    {
        internal AreaStageState(AreaId id, bool enterConsumed, bool boundarySweep, int? nextStayFrame)
        {
            Id = id;
            EnterConsumed = enterConsumed;
            BoundarySweep = boundarySweep;
            NextStayFrame = nextStayFrame;
        }

        /// <summary>
        /// 当前活动区域的实例标识。
        /// </summary>
        public AreaId Id { get; }
        /// <summary>
        /// 是否已消费一次性进入或穿越机会。
        /// </summary>
        public bool EnterConsumed { get; }
        /// <summary>
        /// 区域是否启用边界穿越检测。
        /// </summary>
        public bool BoundarySweep { get; }
        /// <summary>
        /// 已启用周期停留检测时的下次检查帧。
        /// </summary>
        public int? NextStayFrame { get; }
    }

    /// <summary>
    /// 活动投射物的只读浮点视图，用于玩法查询，不用于精确恢复定点状态。
    /// </summary>
    public readonly struct ProjectileRuntimeState
    {
        /// <summary>
        /// 用给定姿态、来源和进度构造查询视图，不推进弹体。
        /// </summary>
        public ProjectileRuntimeState(
            ProjectileId id,
            in Vec3 position,
            in Vec3 direction,
            int launcherActorId,
            int rootActorId,
            int patternSlotIndex,
            int patternSlotCount,
            bool isSuspended,
            in Vec3 spawnPosition = default,
            float distanceTravelled = 0f,
            int spawnFrame = 0,
            float elapsedSeconds = 0f, int arrivedFrame = -1, float linearTravelDistance = 0f)
        {
            ArrivedFrame = arrivedFrame;
            Id = id;
            Position = position;
            Direction = direction;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            PatternSlotIndex = patternSlotIndex;
            PatternSlotCount = patternSlotCount;
            IsSuspended = isSuspended;
            SpawnPosition = spawnPosition;
            DistanceTravelled = distanceTravelled;
            SpawnFrame = spawnFrame;
            ElapsedSeconds = elapsedSeconds;
            LinearTravelDistance = linearTravelDistance;
        }

        /// <summary>
        /// 距离耗尽后进入到点暂停或距离返程的帧；未经历该转换时为负一。
        /// </summary>
        public int ArrivedFrame { get; }
        /// <summary>
        /// 是否记录了出程到达帧；不表示返程已经结束。
        /// </summary>
        public bool HasArrived => ArrivedFrame >= 0;
        /// <summary>
        /// 活动投射物的世界内标识。
        /// </summary>
        public ProjectileId Id { get; }
        /// <summary>
        /// 查询时的世界位置，由活动弹体的定点位置转换而来。
        /// </summary>
        public Vec3 Position { get; }
        /// <summary>
        /// 查询时的当前运动方向。
        /// </summary>
        public Vec3 Direction { get; }
        /// <summary>
        /// 直接发射该投射物的角色标识。
        /// </summary>
        public int LauncherActorId { get; }
        /// <summary>
        /// 发射链根角色的标识。
        /// </summary>
        public int RootActorId { get; }
        /// <summary>
        /// 弹体在一次发射阵型中的槽位索引。
        /// </summary>
        public int PatternSlotIndex { get; }
        /// <summary>
        /// 此次发射阵型的槽位总数。
        /// </summary>
        public int PatternSlotCount { get; }
        /// <summary>
        /// 是否暂停运动与寿命消耗；暂停期间仍可产生周期通知。
        /// </summary>
        public bool IsSuspended { get; }
        /// <summary>
        /// 出生时的世界位置，不随外部改写当前位置而更新。
        /// </summary>
        public Vec3 SpawnPosition { get; }
        /// <summary>
        /// 已计入运行状态的累计路程，按每次帧推进的首尾位移长度累加。
        /// </summary>
        public float DistanceTravelled { get; }
        /// <summary>
        /// 生成参数记录的出生帧。
        /// </summary>
        public int SpawnFrame { get; }
        /// <summary>
        /// 已计入运行状态的模拟秒数，不含暂停或无正向移动量的帧。
        /// </summary>
        public float ElapsedSeconds { get; }
        /// <summary>
        /// 仅在非追踪、非弹射、无定时返程且按距离直接退出，并仍有正距离预算时，提供累计路程与剩余预算之和；其他情况为零。
        /// </summary>
        public float LinearTravelDistance { get; }
    }
}

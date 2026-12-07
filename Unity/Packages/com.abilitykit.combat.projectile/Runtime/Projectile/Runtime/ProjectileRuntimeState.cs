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

    public readonly struct ProjectileRuntimeState
    {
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

        public int ArrivedFrame { get; }
        public bool HasArrived => ArrivedFrame >= 0;
        public ProjectileId Id { get; }
        public Vec3 Position { get; }
        public Vec3 Direction { get; }
        public int LauncherActorId { get; }
        public int RootActorId { get; }
        public int PatternSlotIndex { get; }
        public int PatternSlotCount { get; }
        public bool IsSuspended { get; }
        public Vec3 SpawnPosition { get; }
        public float DistanceTravelled { get; }
        public int SpawnFrame { get; }
        public float ElapsedSeconds { get; }
        /// <summary>
        /// ??????????????????????????????
        /// </summary>
        public float LinearTravelDistance { get; }
    }
}

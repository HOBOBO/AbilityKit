using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 区域加入活动列表时记录的出生通知，不表示已执行首次重叠检测。
    /// </summary>
    public readonly struct AreaSpawnEvent
    {
        /// <summary>
        /// 新生成的区域标识。
        /// </summary>
        public readonly AreaId Area;
        /// <summary>
        /// 区域生成参数指定的所属方标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 调用方传入的生成帧。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 出生时的区域位置；跟随目标的区域可在后续步进中更新位置。
        /// </summary>
        public readonly Vec3 Center;
        /// <summary>
        /// 区域出生时的实际半径，不一定等于配置的最大半径。
        /// </summary>
        public readonly float Radius;

        /// <summary>
        /// 构造带初始位置和半径的出生通知。
        /// </summary>
        public AreaSpawnEvent(AreaId area, int ownerId, int frame, in Vec3 center, float radius)
        {
            Area = area;
            OwnerId = ownerId;
            Frame = frame;
            Center = center;
            Radius = radius;
        }
    }

    /// <summary>
    /// 记录新重叠或一次完整扫掠穿越的候选通知；业务接受资格需另行检查。
    /// </summary>
    public readonly struct AreaEnterEvent
    {
        /// <summary>
        /// 产生进入候选的区域标识。
        /// </summary>
        public readonly AreaId Area;
        /// <summary>
        /// 区域所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 进入或跨越区域的碰撞体标识，不等同于角色标识。
        /// </summary>
        public readonly ColliderId Collider;
        /// <summary>
        /// 检测到进入或穿越的模拟帧。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 普通重叠进入为零；完整扫掠穿越沿矩形右轴为正一，逆向为负一。
        /// </summary>
        public readonly int CrossingDirection;

        /// <summary>
        /// 构造进入候选；不提供穿越方向时表示普通重叠进入。
        /// </summary>
        public AreaEnterEvent(AreaId area, int ownerId, ColliderId collider, int frame, int crossingDirection = 0)
        {
            Area = area;
            OwnerId = ownerId;
            Collider = collider;
            Frame = frame;
            CrossingDirection = crossingDirection;
        }
    }

    /// <summary>
    /// 区域周期检测到期时为当前重叠项记录的通知；本帧新进入者也可收到。
    /// </summary>
    public readonly struct AreaStayEvent
    {
        /// <summary>
        /// 产生周期通知的区域标识。
        /// </summary>
        public readonly AreaId Area;
        /// <summary>
        /// 区域所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 通知时仍在检测范围内的碰撞体标识。
        /// </summary>
        public readonly ColliderId Collider;
        /// <summary>
        /// 本次周期通知记录的模拟帧。
        /// </summary>
        public readonly int Frame;

        /// <summary>
        /// 构造针对单个重叠碰撞体的周期通知。
        /// </summary>
        public AreaStayEvent(AreaId area, int ownerId, ColliderId collider, int frame)
        {
            Area = area;
            OwnerId = ownerId;
            Collider = collider;
            Frame = frame;
        }
    }

    /// <summary>
    /// 记录碰撞体离开区域，或区域自然到期时结束其上次检测记录的重叠。
    /// </summary>
    public readonly struct AreaExitEvent
    {
        /// <summary>
        /// 结束重叠的区域标识。
        /// </summary>
        public readonly AreaId Area;
        /// <summary>
        /// 区域所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 不再维持重叠记录的碰撞体标识。
        /// </summary>
        public readonly ColliderId Collider;
        /// <summary>
        /// 确认离开或结算自然到期的模拟帧。
        /// </summary>
        public readonly int Frame;

        /// <summary>
        /// 构造单个碰撞体的退出通知，不移除区域。
        /// </summary>
        public AreaExitEvent(AreaId area, int ownerId, ColliderId collider, int frame)
        {
            Area = area;
            OwnerId = ownerId;
            Collider = collider;
            Frame = frame;
        }
    }

    /// <summary>
    /// 区域自然到期、主动退场或跟随目标不可用时的结束通知；静默撤销不产生此通知。
    /// </summary>
    public readonly struct AreaExpireEvent
    {
        /// <summary>
        /// 结束活动的区域标识。
        /// </summary>
        public readonly AreaId Area;
        /// <summary>
        /// 区域所属方的标识。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 区域结束活动的模拟帧。
        /// </summary>
        public readonly int Frame;

        /// <summary>
        /// 构造区域结束通知，不包括具体退场原因或重叠目标。
        /// </summary>
        public AreaExpireEvent(AreaId area, int ownerId, int frame)
        {
            Area = area;
            OwnerId = ownerId;
            Frame = frame;
        }
    }
}

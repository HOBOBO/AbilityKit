namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 区分投射物被移除的原因；到点暂停或切换返程本身不属于退出。
    /// </summary>
    public enum ProjectileExitReason
    {
        /// <summary>
        /// 未指明具体退出原因。
        /// </summary>
        Unknown = 0,
        /// <summary>
        /// 普通命中处理终止了投射物。
        /// </summary>
        Hit = 1,
        /// <summary>
        /// 帧推进时发现剩余存活帧已耗尽。
        /// </summary>
        Lifetime = 2,
        /// <summary>
        /// 出程距离预算耗尽且响应为直接退出。
        /// </summary>
        MaxDistance = 3,
        /// <summary>
        /// 调用方主动移除投射物。
        /// </summary>
        Manual = 4,
        /// <summary>
        /// 返程时已进入目标的停靠距离。
        /// </summary>
        ReturnArrived = 5,
        /// <summary>
        /// 返程时无法取得发射者或根发射者的目标位置。
        /// </summary>
        ReturnTargetLost = 6,
        /// <summary>
        /// 追踪时无法取得所跟踪角色的位置。
        /// </summary>
        TrackingTargetLost = 7,
        /// <summary>
        /// 碰撞仲裁拦截了投射物，未提交此次接触的普通命中。
        /// </summary>
        Blocked = 8,
    }
}

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// blink Action 的强类型参数。
    /// </summary>
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.Blink,
        AuthoringDisplayName = "闪现", AuthoringCategory = "Action/Motion")]
    public readonly struct BlinkArgs
    {
        /// <summary>
        /// 闪烁距离，单位为逻辑距离。
        /// </summary>
        public readonly float Distance;

        /// <summary>
        /// 闪烁方向模式：0=朝技能瞄准方向，1=朝目标方向。
        /// </summary>
        public readonly int DirectionMode;

        /// <summary>
        /// 运动优先级。
        /// </summary>
        public readonly int Priority;

        /// <summary>
        /// 是否应用到释放者，默认 caster。
        /// </summary>
        public readonly bool ApplyToCaster;

        /// <summary>
        /// 是否可穿墙：为真时跳过途中墙体检测，终点仍独立校正。
        /// </summary>
        public readonly bool PassThroughWalls;

        /// <summary>
        /// 终点重叠时是否选最近的安全采样点；默认沿施法方向回退。
        /// </summary>
        public readonly bool ProjectToNearestFree;

        /// <summary>
        /// 构造瞬时位移请求；途中穿墙与终点修正独立配置。
        /// </summary>
        public BlinkArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0d, false, "distance", "dist")] float distance,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "direction_mode", "directionmode", "dir_mode")] int directionMode = 0,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 15d, false, "priority")] int priority = 15,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1d, false, "apply_to_caster", "applytocaster")] bool applyToCaster = true,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0d, false, "pass_through_walls", "passthroughwalls", "pass_walls", "passwalls")] bool passThroughWalls = false,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0d, false, "project_to_nearest_free")] bool projectToNearestFree = false)
        {
            Distance = distance;
            DirectionMode = directionMode;
            Priority = priority;
            ApplyToCaster = applyToCaster;
            PassThroughWalls = passThroughWalls;
            ProjectToNearestFree = projectToNearestFree;
        }

        public static BlinkArgs Default => new BlinkArgs(0f, 0, 15, true, false);
    }
}

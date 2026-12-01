#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述时间线上的一个动作，不负责推进场景。
    /// </summary>
    public sealed class TestTimelineStep
    {
        /// <summary>
        /// 相对场景起点的触发时间，单位毫秒。
        /// </summary>
        public int AtMs { get; init; }

        /// <summary>
        /// 由载体解释的动作标识。
        /// </summary>
        public string Action { get; init; } = string.Empty;

        /// <summary>
        /// 可选的执行者别名。
        /// </summary>
        public string? ActorAlias { get; init; }

        /// <summary>
        /// 可选的目标别名。
        /// </summary>
        public string? TargetAlias { get; init; }

        /// <summary>
        /// 由载体解释的槽位编号。
        /// </summary>
        public int Slot { get; init; }

        /// <summary>
        /// 可选的动作位置。
        /// </summary>
        public TestVector3? Position { get; init; }

        /// <summary>
        /// 可选的动作方向。
        /// </summary>
        public TestVector3? Direction { get; init; }

        /// <summary>
        /// 动作持续时间，单位毫秒，不得为负。
        /// </summary>
        public int DurationMs { get; init; }
    }
}

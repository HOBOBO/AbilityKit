#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 定义场景结构校验识别的结束条件标识。
    /// </summary>
    public static class TestEndConditionKinds
    {
        /// <summary>
        /// 按时间线完成条件结束。
        /// </summary>
        public const string TimelineComplete = "timeline_complete";

        /// <summary>
        /// 到达指定时长时结束。
        /// </summary>
        public const string Duration = "duration";
    }
}

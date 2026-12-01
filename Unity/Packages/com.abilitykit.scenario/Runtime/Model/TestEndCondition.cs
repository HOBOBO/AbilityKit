#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述正常完成条件，不取代执行时限。
    /// </summary>
    public sealed class TestEndCondition
    {
        /// <summary>
        /// 完成条件标识，取值见 TestEndConditionKinds。
        /// </summary>
        public string Kind { get; init; } = TestEndConditionKinds.TimelineComplete;

        /// <summary>
        /// 固定时长结束点，单位毫秒；仅 Duration 模式使用。
        /// </summary>
        public int DurationMs { get; init; }
    }
}

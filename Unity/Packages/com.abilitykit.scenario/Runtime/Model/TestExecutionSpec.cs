#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 定义由宿主执行的 Tick 和结束策略。
    /// </summary>
    public sealed class TestExecutionSpec
    {
        /// <summary>
        /// 每秒 Tick 数，结构校验接受 1 至 240。
        /// </summary>
        public int TickRate { get; init; } = 30;

        /// <summary>
        /// 独立的执行上限，单位毫秒。
        /// </summary>
        public int MaxDurationMs { get; init; } = 30_000;

        /// <summary>
        /// 结束条件达成后的收尾时长，单位毫秒。
        /// </summary>
        public int SettleDurationMs { get; init; } = 500;

        /// <summary>
        /// 用例正常结束的判定条件。
        /// </summary>
        public TestEndCondition EndCondition { get; init; } = new TestEndCondition();
    }
}

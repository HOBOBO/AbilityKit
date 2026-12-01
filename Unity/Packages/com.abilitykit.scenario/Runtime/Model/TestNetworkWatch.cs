#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述可选网络观察条件；本包不监听网络或执行比较。
    /// </summary>
    public sealed class TestNetworkWatch
    {
        /// <summary>
        /// 载体要观察的消息或事项名称。
        /// </summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// 观察方向标识，默认 both。
        /// </summary>
        public string Direction { get; init; } = "both";

        /// <summary>
        /// 可选的角色过滤条件。
        /// </summary>
        public string? ActorAlias { get; init; }

        /// <summary>
        /// 由载体解释的属性名。
        /// </summary>
        public string? Property { get; init; }

        /// <summary>
        /// 由载体解释的比较方式。
        /// </summary>
        public string? Comparator { get; init; }

        /// <summary>
        /// 交给载体比较的期望值。
        /// </summary>
        public string? ExpectedValue { get; init; }
    }
}

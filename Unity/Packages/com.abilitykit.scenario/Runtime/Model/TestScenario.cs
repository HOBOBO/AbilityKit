#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述测试场景的数据，不负责创建世界、推进时间或执行断言。
    /// </summary>
    public sealed class TestScenario
    {
        /// <summary>
        /// 场景文档声明的版本；本包不根据它自动迁移。
        /// </summary>
        public string SchemaVersion { get; init; } = "1.0";

        /// <summary>
        /// 用例标识；结构校验要求非空。
        /// </summary>
        public string CaseId { get; init; } = string.Empty;

        /// <summary>
        /// 由载体解释的世界配置标识；结构校验要求非空。
        /// </summary>
        public string WorldProfileId { get; init; } = "default";

        /// <summary>
        /// 执行载体标识，仅供宿主选择执行入口。
        /// </summary>
        public string Carrier { get; init; } = "dotnet.console";

        /// <summary>
        /// 未提供显式执行策略时使用的每秒 Tick 数。
        /// </summary>
        public int TickRate { get; init; } = 30;

        /// <summary>
        /// 交给载体使用的种子。
        /// </summary>
        public int Seed { get; init; }

        /// <summary>
        /// 未提供显式执行策略时使用的毫秒时限。
        /// </summary>
        public int TimeoutMs { get; init; } = 30_000;

        /// <summary>
        /// 可选的完整执行策略；未提供时由 TickRate 和 TimeoutMs 补出。
        /// </summary>
        public TestExecutionSpec? Execution { get; init; }
        /// <summary>
        /// 交给世界配置解释的附加参数。
        /// </summary>
        public IReadOnlyDictionary<string, string> WorldParameters { get; init; } = new Dictionary<string, string>();

        /// <summary>
        /// 可选的导航配置引用，由载体解析。
        /// </summary>
        public string? NavigationProfileId { get; init; }

        /// <summary>
        /// 可选的环境配置引用，由载体解析。
        /// </summary>
        public string? EnvironmentProfileId { get; init; }

        /// <summary>
        /// 场景中的障碍描述。
        /// </summary>
        public IReadOnlyList<TestObstacle> Obstacles { get; init; } = Array.Empty<TestObstacle>();

        /// <summary>
        /// 场景中的角色描述。
        /// </summary>
        public IReadOnlyList<TestActor> Actors { get; init; } = Array.Empty<TestActor>();

        /// <summary>
        /// 场景开始前交给载体处理的准备动作。
        /// </summary>
        public IReadOnlyList<TestSetupAction> Setup { get; init; } = Array.Empty<TestSetupAction>();

        /// <summary>
        /// 按指定时间交给载体处理的动作。
        /// </summary>
        public IReadOnlyList<TestTimelineStep> Timeline { get; init; } = Array.Empty<TestTimelineStep>();

        /// <summary>
        /// 按指定时间交给载体处理的扩展命令。
        /// </summary>
        public IReadOnlyList<TestCommand> Commands { get; init; } = Array.Empty<TestCommand>();

        /// <summary>
        /// 由载体解释的网络观察声明。
        /// </summary>
        public IReadOnlyList<TestNetworkWatch> NetworkWatches { get; init; } = Array.Empty<TestNetworkWatch>();

        /// <summary>
        /// 由项目解释的断言数据；本包不执行断言。
        /// </summary>
        public object? Expectations { get; init; }

        /// <summary>
        /// 返回显式执行策略；否则从旧字段构造策略，沿用时间线完成和 500 毫秒收尾的默认值。
        /// </summary>
        public TestExecutionSpec ResolveExecution() => Execution ?? new TestExecutionSpec
        {
            TickRate = TickRate,
            MaxDurationMs = TimeoutMs,
        };
    }
}

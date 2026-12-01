#nullable enable

using System.Collections.Generic;

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述一条由载体解释的扩展命令。
    /// </summary>
    public sealed class TestCommand
    {
        /// <summary>
        /// 相对场景起点的触发时间，单位毫秒。
        /// </summary>
        public int AtMs { get; init; }

        /// <summary>
        /// 命令标识，结构校验要求非空。
        /// </summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// 可选的执行者别名。
        /// </summary>
        public string? ActorAlias { get; init; }

        /// <summary>
        /// 可选的目标别名。
        /// </summary>
        public string? TargetAlias { get; init; }
        /// <summary>
        /// 交给载体解释的命令参数。
        /// </summary>
        public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();
    }
}

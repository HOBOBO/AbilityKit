using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 可选的条件依赖声明。运行时只会在依赖键变化后重评估该条件；
    /// 未实现此接口的条件保持逐 Tick 轮询语义。
    /// </summary>
    public interface ConditionDependencyProvider
    {
        /// <summary>
        /// 声明影响条件结果的黑板键。登记重评估时会复制键名并记录版本，键名须非空且已声明。
        /// 空列表表示没有可触发重评估的键变化，不等于逐帧轮询。
        /// </summary>
        IReadOnlyList<string> BlackboardDependencies { get; }
    }
}

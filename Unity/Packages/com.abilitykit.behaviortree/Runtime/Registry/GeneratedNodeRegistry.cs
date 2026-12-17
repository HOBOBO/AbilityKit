using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Registry
{
    /// <summary>
    /// 将宿主提供的显式注册模块应用到节点注册中心，无需扫描程序集。
    /// </summary>
    public static class GeneratedNodeRegistry
    {
        /// <summary>
        /// 按模块集合的枚举顺序向同一注册中心注册。
        /// 模块抛出异常时停止后续注册并传播异常，已写入的条目不会回滚。
        /// </summary>
        public static void RegisterAll(NodeRegistry registry, IEnumerable<NodeRegistryModule> modules)
        {
            foreach (var module in modules)
            {
                module.Register(registry);
            }
        }
    }
}

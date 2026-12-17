namespace AbilityKit.BehaviorTree.Registry
{
    /// <summary>
    /// 封装一组节点描述的显式注册逻辑，允许宿主组合多个模块而不依赖反射扫描。
    /// </summary>
    public interface NodeRegistryModule
    {
        /// <summary>
        /// 将模块管理的节点描述添加到指定注册中心；冲突策略由模块使用的注册入口决定。
        /// </summary>
        void Register(NodeRegistry registry);
    }
}

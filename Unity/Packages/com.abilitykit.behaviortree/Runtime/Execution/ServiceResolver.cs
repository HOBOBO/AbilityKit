namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 节点通过此接口按类型获取领域服务，不依赖具体的宿主装配。
    /// </summary>
    public interface ServiceResolver
    {
        /// <summary>
        /// 获取指定类型的必需服务；调用方应先确保宿主已提供该服务。
        /// </summary>
        T Resolve<T>() where T : class;
        /// <summary>
        /// 尝试获取指定类型的服务；返回 <see langword="false"/> 时不可使用输出值。
        /// </summary>
        bool TryResolve<T>(out T service) where T : class;
    }
}

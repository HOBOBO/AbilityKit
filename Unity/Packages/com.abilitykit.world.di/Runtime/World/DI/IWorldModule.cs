namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 在容器构建之前向世界装配过程提供服务注册。
    /// </summary>
    public interface IWorldModule
    {
        /// <summary>
        /// 向传入的构建器写入注册；模块排序与应用时机由调用方负责。
        /// </summary>
        void Configure(WorldContainerBuilder builder);
    }
}

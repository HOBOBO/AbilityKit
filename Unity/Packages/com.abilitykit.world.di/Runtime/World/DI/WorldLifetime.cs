namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 指定世界服务实例的缓存层级；是否由容器持有另由所有权和生命周期共同决定。
    /// </summary>
    public enum WorldLifetime
    {
        /// <summary>
        /// 每次解析调用工厂，不缓存且不加入容器的释放队列。
        /// </summary>
        Transient = 0,
        /// <summary>
        /// 由每个作用域独立缓存；根解析器不能直接解析。
        /// </summary>
        Scoped = 1,
        /// <summary>
        /// 由根容器缓存，各作用域共享；首次创建时使用根解析器。
        /// </summary>
        Singleton = 2
    }
}

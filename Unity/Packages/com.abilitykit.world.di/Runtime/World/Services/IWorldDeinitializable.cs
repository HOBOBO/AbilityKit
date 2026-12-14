using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 声明由容器或作用域持有的实例在释放前需要额外清理。
    /// </summary>
    public interface IWorldDeinitializable : IService
    {
        /// <summary>
        /// 释放所属缓存时、调用实例的释放方法前执行；不要求实例已成功初始化。
        /// </summary>
        void OnDeinit(IWorldResolver services);
    }
}

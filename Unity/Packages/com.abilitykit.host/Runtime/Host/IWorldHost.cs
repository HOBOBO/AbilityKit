using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 暴露世界创建、查找、销毁及宿主步进入口；不规定会话采用何种同步模式。
    /// </summary>
    public interface IWorldHost
    {
        /// <summary>
        /// 宿主使用的世界管理器；直接访问不等价于调用宿主入口。
        /// </summary>
        IWorldManager Worlds { get; }

        /// <summary>
        /// 按创建选项装配并登记世界，返回由宿主侧管理的实例。
        /// </summary>
        IWorld CreateWorld(WorldCreateOptions options);
        /// <summary>
        /// 请求销毁指定世界，找不到时返回假；异常策略由宿主及管理器实现决定。
        /// </summary>
        bool DestroyWorld(WorldId id);
        /// <summary>
        /// 按身份查询当前已登记的世界，成功也不转移所有权。
        /// </summary>
        bool TryGetWorld(WorldId id, out IWorld world);

        /// <summary>
        /// 请求按给定逻辑秒数推进一次宿主；不返回任何逐世界提交或确认结果。
        /// </summary>
        void Tick(float deltaTime);
    }
}

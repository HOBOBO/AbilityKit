using System.Collections.Generic;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.World.Abstractions
{
    /// <summary>
    /// 传给世界工厂的可变装配输入；构造选项本身不验证世界身份或配置。
    /// </summary>
    public sealed class WorldCreateOptions
    {
        /// <summary>
        /// 请求创建的世界身份；工厂返回的世界应使用相同标识。
        /// </summary>
        public WorldId Id;
        /// <summary>
        /// 用于选择世界实现的注册键。
        /// </summary>
        public string WorldType;
        /// <summary>
        /// 供支持该选项的实现使用的服务构建器；未提供时由具体实现决定默认行为。
        /// </summary>
        public WorldContainerBuilder ServiceBuilder;
        /// <summary>
        /// 按类型传递额外装配参数；键和值的契约由消费这些参数的世界实现定义。
        /// </summary>
        public readonly Dictionary<System.Type, object> Extensions = new Dictionary<System.Type, object>();
        /// <summary>
        /// 调用方提供的装配模块；最终应用顺序由世界实现决定。
        /// </summary>
        public readonly List<IWorldModule> Modules = new List<IWorldModule>();

        /// <summary>
        /// 创建尚未指定身份和世界类型的选项，扩展与模块集合均为空。
        /// </summary>
        public WorldCreateOptions() { }

        /// <summary>
        /// 创建带指定身份及类型的选项；不在此处验证两者是否合法。
        /// </summary>
        public WorldCreateOptions(WorldId id, string worldType)
        {
            Id = id;
            WorldType = worldType;
        }
    }
}

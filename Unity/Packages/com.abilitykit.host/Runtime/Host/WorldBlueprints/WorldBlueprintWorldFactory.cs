using System;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.Host.WorldBlueprints
{
    /// <summary>
    /// 在底层工厂创建前应用可选蓝图，不改变工厂返回实例的初始化或所有权契约。
    /// </summary>
    public sealed class WorldBlueprintWorldFactory : IWorldFactory
    {
        private readonly IWorldFactory _inner;
        private readonly IWorldBlueprintRegistry _blueprints;

        /// <summary>
        /// 绑定非空底层工厂和可选蓝图注册表，不在构造时执行蓝图。
        /// </summary>
        public WorldBlueprintWorldFactory(IWorldFactory inner, IWorldBlueprintRegistry blueprints)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _blueprints = blueprints;
        }

        /// <summary>
        /// 用当前类型匹配并应用蓝图，再把同一选项交给底层工厂。
        /// 配置失败时不调用底层工厂，也不会恢复已经修改的选项。
        /// </summary>
        public IWorld Create(WorldCreateOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            if (_blueprints != null && _blueprints.TryGet(options.WorldType, out var blueprint))
            {
                blueprint.Configure(options);
            }

            return _inner.Create(options);
        }
    }
}

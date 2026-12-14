using System;
using AbilityKit.Ability.Host.Builder.Components;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.Host.WorldBlueprints;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.Host.Builder
{
    /// <summary>
    /// 在实际工厂之前应用可选的世界蓝图；未配置实际构造工厂时只报告缺少工厂，不提供默认世界实现。
    /// </summary>
    public sealed class DefaultWorldFactory : IWorldFactory
    {
        private readonly IWorldBlueprintRegistry _blueprintRegistry;
        private readonly IWorldFactory _fallbackFactory;

        /// <summary>
        /// 创建未配置蓝图和实际构造工厂的入口；默认后备工厂不能生成任何世界。
        /// </summary>
        public DefaultWorldFactory()
            : this(null, null)
        {
        }

        /// <summary>
        /// 使用可选的蓝图注册表配置选项；仅提供蓝图仍不足以创建实际世界。
        /// </summary>
        public DefaultWorldFactory(IWorldBlueprintRegistry blueprintRegistry)
            : this(blueprintRegistry, null)
        {
        }

        /// <summary>
        /// 绑定可选蓝图和实际构造工厂；后者为空时使用会报告未注册工厂的默认入口。
        /// </summary>
        public DefaultWorldFactory(IWorldBlueprintRegistry blueprintRegistry, IWorldFactory fallbackFactory)
        {
            _blueprintRegistry = blueprintRegistry;
            _fallbackFactory = fallbackFactory ?? CreateDefaultFallbackFactory();
        }

        /// <summary>
        /// 先按世界类型配置原选项，再交给后备工厂；不初始化世界，也不补偿蓝图已经做出的修改。
        /// </summary>
        public IWorld Create(WorldCreateOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            if (_blueprintRegistry != null && _blueprintRegistry.TryGet(options.WorldType, out var blueprint))
            {
                blueprint.Configure(options);
            }

            return _fallbackFactory.Create(options);
        }

        private static IWorldFactory CreateDefaultFallbackFactory()
        {
            var registry = new WorldTypeRegistry();
            registry.Register("default", options => throw new InvalidOperationException("No world factory registered. Please use BlueprintRegistry or register a world factory."));
            return new RegistryWorldFactory(registry);
        }
    }
}

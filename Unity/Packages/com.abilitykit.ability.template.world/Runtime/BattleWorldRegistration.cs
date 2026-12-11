using System;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.Template.World
{
    /// <summary>
    /// 将战斗模板接入已有的世界类型注册表。
    /// </summary>
    public static class BattleWorldRegistration
    {
        /// <summary>
        /// 以宿主指定的类型名注册战斗适配器。用 BattleWorldSetup 创建对应的选项。
        /// </summary>
        public static WorldTypeRegistry RegisterBattleTemplate(this WorldTypeRegistry registry, string worldType)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            return registry.Register(worldType, options =>
            {
                if (!options.Extensions.TryGetValue(typeof(BattleWorldSetup), out var value) || !(value is BattleWorldSetup setup))
                    throw new ArgumentException("BattleWorldSetup is required. Use BattleWorldSetup.CreateOptions.", nameof(options));
                return new ManagedBattleWorld(options, setup);
            });
        }
    }
}

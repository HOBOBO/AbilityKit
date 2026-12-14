using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.WorldBlueprints
{
    /// <summary>
    /// 按世界类型查询创建选项的配置蓝图；查询本身不应用蓝图或创建世界。
    /// </summary>
    public interface IWorldBlueprintRegistry
    {
        /// <summary>
        /// 尝试查询指定世界类型的蓝图；返回假时不使用输出值。
        /// </summary>
        bool TryGet(string worldType, out IWorldBlueprint blueprint);
    }
}

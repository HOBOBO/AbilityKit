using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.Share.ECS
{
    /// <summary>
    /// 技能运行时访问 ECS 世界的接口，由宿主提供具体适配实现。
    /// </summary>
    public interface IEcsWorld
    {
        /// <summary>
        /// 当前世界的服务解析器，用于取得该世界装配的运行时服务。
        /// </summary>
        IWorldResolver Services { get; }

        /// <summary>
        /// 查询实体标识是否仍能在当前世界中找到对应实体，不创建单位门面。
        /// </summary>
        /// <param name="id">要查询的实体标识。</param>
        /// <returns>实体当前存在时返回真。</returns>
        bool Exists(EcsEntityId id);

        /// <summary>
        /// 将当前世界的实体标识解析为技能系统可访问的单位门面。
        /// </summary>
        IUnitResolver Units { get; }
    }
}

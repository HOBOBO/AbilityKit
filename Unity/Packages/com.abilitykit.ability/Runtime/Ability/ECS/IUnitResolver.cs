namespace AbilityKit.Ability.Share.ECS
{
    using AbilityKit.ECS;

    /// <summary>
    /// 将所属世界中的实体标识映射为单位门面，隔离技能系统与具体 ECS 查找方式。
    /// </summary>
    public interface IUnitResolver
    {
        /// <summary>
        /// 尝试取得当前可解析的单位门面；未找到单位或标识无效时返回假。
        /// </summary>
        /// <param name="id">要查找的实体标识。</param>
        /// <param name="unit">成功时输出对应的单位门面。</param>
        /// <returns>成功取得门面时返回真；调用方只应在成功时使用输出值。</returns>
        bool TryResolve(EcsEntityId id, out IUnitFacade unit);
    }
}

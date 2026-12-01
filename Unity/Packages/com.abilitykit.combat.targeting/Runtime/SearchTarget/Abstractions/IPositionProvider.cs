namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 位置提供者接口
    /// </summary>
    public interface IPositionProvider
    {
        /// <summary>
        /// 按宿主约定的平面和单位读取位置；不可用时返回失败，调用方不读取输出位置。
        /// </summary>
        bool TryGetPosition(EntityId entity, out Vec2 position);
    }
}

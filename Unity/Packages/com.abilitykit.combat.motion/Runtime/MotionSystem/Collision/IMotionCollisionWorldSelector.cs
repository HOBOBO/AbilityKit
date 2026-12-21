namespace AbilityKit.Combat.MotionSystem.Collision
{
    /// <summary>
    /// 为单次求解选择碰撞查询视图，不改变其他移动体所使用的查询条件。
    /// </summary>
    public interface IMotionCollisionWorldSelector
    {
        /// <summary>
        /// 按选择键返回本次求解使用的碰撞查询视图；不支持该键时返回空引用。
        /// </summary>
        IMotionCollisionWorld Select(int selectionKey);
    }
}

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 投射物世界分配的弹体标识，用于查找活动实例及关联事件。
    /// </summary>
    public readonly struct ProjectileId
    {
        /// <summary>
        /// 原始整数标识；世界按正值查找，默认值零不表示活动实例。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装传入的整数，不验证其是否对应活动实例。
        /// </summary>
        public ProjectileId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 返回原始整数标识的文本表示。
        /// </summary>
        public override string ToString() => Value.ToString();
    }
}

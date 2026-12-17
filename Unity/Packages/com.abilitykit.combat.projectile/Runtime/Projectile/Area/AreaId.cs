namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 区域世界分配的实例标识，用于查询、移除及关联通知。
    /// </summary>
    public readonly struct AreaId
    {
        /// <summary>
        /// 原始整数标识；有效的回滚区域条目使用正值。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装传入的整数，不检查区域是否存在。
        /// </summary>
        public AreaId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 返回原始整数标识的文本表示。
        /// </summary>
        public override string ToString() => Value.ToString();
    }
}

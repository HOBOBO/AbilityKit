namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 投射物服务分配的未来发射任务标识，用于查询或取消任务，不标识已发出的弹体。
    /// </summary>
    public readonly struct ProjectileScheduleId
    {
        /// <summary>
        /// 服务分配的原始整数标识；回滚载荷中的任务标识必须为正且不重复。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装传入的整数，不检查对应任务是否存在。
        /// </summary>
        public ProjectileScheduleId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 返回任务原始整数标识的文本表示。
        /// </summary>
        public override string ToString() => Value.ToString();
    }
}

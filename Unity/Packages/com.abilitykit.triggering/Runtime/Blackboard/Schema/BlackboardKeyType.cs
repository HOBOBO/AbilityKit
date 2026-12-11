namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 声明黑板键对应的值槽类型；未知类型不应作为实际声明。
    /// </summary>
    public enum BlackboardKeyType
    {
        /// <summary>
        /// 未声明可用值类型。
        /// </summary>
        Unknown = 0,
        /// <summary>
        /// 布尔值槽。
        /// </summary>
        Bool = 1,
        /// <summary>
        /// 整数值槽。
        /// </summary>
        Int = 2,
        /// <summary>
        /// 单精度浮点值槽。
        /// </summary>
        Float = 3,
        /// <summary>
        /// 双精度浮点值槽。
        /// </summary>
        Double = 4,
        /// <summary>
        /// 字符串值槽。
        /// </summary>
        String = 5,
    }
}

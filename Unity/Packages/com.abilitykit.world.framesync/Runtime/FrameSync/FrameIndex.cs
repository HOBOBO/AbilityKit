namespace AbilityKit.Ability.FrameSync
{
    /// <summary>
    /// 表示一条模拟时间线上的整数帧号，不包含同步会话或确认游标。
    /// </summary>
    public readonly struct FrameIndex
    {
        /// <summary>
        /// 保存原始帧号；此类型不限制数值范围。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装给定帧号，不验证它是否位于当前历史窗口内。
        /// </summary>
        public FrameIndex(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 返回帧号的十进制文本，供日志和诊断使用。
        /// </summary>
        public override string ToString() => Value.ToString();
    }
}

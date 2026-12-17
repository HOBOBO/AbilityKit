namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 保存供同一模拟帧比较的世界状态摘要，不包含帧号或原始状态。
    /// </summary>
    public readonly struct WorldStateHash
    {
        /// <summary>
        /// 保存无符号三十二位哈希值。
        /// </summary>
        public readonly uint Value;

        /// <summary>
        /// 包装已经算出的哈希，不读取或校验世界状态。
        /// </summary>
        public WorldStateHash(uint value)
        {
            Value = value;
        }

        /// <summary>
        /// 返回哈希数值的诊断文本。
        /// </summary>
        public override string ToString() => Value.ToString();
    }

    /// <summary>
    /// 按帧查询世界状态摘要，以供预测与权威结果进行比较。
    /// </summary>
    public interface IWorldStateHashProvider
    {
        /// <summary>
        /// 尝试读取指定帧的摘要；返回假表示没有可用结果。
        /// </summary>
        bool TryGetHash(FrameIndex frame, out WorldStateHash hash);
    }
}

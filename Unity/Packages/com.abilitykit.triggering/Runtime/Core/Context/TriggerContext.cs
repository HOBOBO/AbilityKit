namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 轻量的触发上下文标记，记录帧与序号，不承载事件载荷。
    /// </summary>
    public readonly struct TriggerContext
    {
        /// <summary>
        /// 宿主提供的帧索引。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 宿主提供的顺序标记，不在该结构内递增。
        /// </summary>
        public readonly int Sequence;

        /// <summary>
        /// 保存帧索引与顺序标记，不推进时钟。
        /// </summary>
        public TriggerContext(int frame, int sequence)
        {
            Frame = frame;
            Sequence = sequence;
        }
    }
}

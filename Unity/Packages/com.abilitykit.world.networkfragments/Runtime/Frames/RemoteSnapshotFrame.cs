using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 关联远端帧号和该帧的快照信封；结构体只读不意味着信封数组不可变。
    /// </summary>
    public readonly struct RemoteSnapshotFrame
    {
        /// <summary>
        /// 保存帧号和传入的信封数组引用，不复制数组或信封。
        /// </summary>
        public RemoteSnapshotFrame(FrameIndex frame, ISnapshotEnvelope[] envelopes)
        {
            Frame = frame;
            Envelopes = envelopes;
        }

        /// <summary>
        /// 获取信封分组对应的远端帧号。
        /// </summary>
        public FrameIndex Frame { get; }

        /// <summary>
        /// 获取原信封数组；默认结构体不包含数组。
        /// </summary>
        public ISnapshotEnvelope[] Envelopes { get; }
    }
}

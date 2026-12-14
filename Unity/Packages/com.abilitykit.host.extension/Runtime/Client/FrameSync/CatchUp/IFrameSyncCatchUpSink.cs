namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 供帧同步消费方接收一段连续输入历史，不定义世界推进时机。
    /// </summary>
    public interface IFrameSyncCatchUpSink
    {
        /// <summary>
        /// 接收标明世界及起始帧的批次；实际消费和校验由实现定义。
        /// </summary>
        void ApplyCatchUp(in FrameSyncCatchUpPayload payload);
    }
}

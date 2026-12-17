namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义接收单条录制事件的回放处理器。
    /// </summary>
    public interface IReplayEventHandler
    {
        /// <summary>
        /// 处理读取出的事件，由实现决定所需解码及分发行为。
        /// </summary>
        void Handle(in RecordEvent e);
    }
}

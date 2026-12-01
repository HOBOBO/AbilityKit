namespace AbilityKit.Timer
{
    /// <summary>
    /// 读取经过时间并重设计时起点，不负责派发任务。
    /// </summary>
    public interface ITimer
    {
        /// <summary>
        /// 获取自计时起点以来的秒数。
        /// </summary>
        float Elapsed { get; }

        /// <summary>
        /// 重新设定计时起点。
        /// </summary>
        void Reset();
    }
}

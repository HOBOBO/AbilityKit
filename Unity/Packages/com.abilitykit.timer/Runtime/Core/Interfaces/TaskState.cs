namespace AbilityKit.Timer
{
    /// <summary>
    /// 调度任务状态
    /// </summary>
    public enum TaskState : byte
    {
        /// <summary>
        /// 任务等待执行。
        /// </summary>
        Pending = 0,

        /// <summary>
        /// 任务仍可推进，不代表回调此刻正在运行。
        /// </summary>
        Running = 1,

        /// <summary>
        /// 任务达到结束条件或被显式标记完成。
        /// </summary>
        Completed = 2,

        /// <summary>
        /// 任务已被标记取消。
        /// </summary>
        Canceled = 3,

        /// <summary>
        /// 任务实现将结束报告为超时。
        /// </summary>
        TimedOut = 4,
    }
}

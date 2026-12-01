namespace AbilityKit.Timer
{
    /// <summary>
    /// 表示可调度的任务；状态和时间可供查询，任务加入调度器后由其推进。
    /// </summary>
    public interface IScheduledTask
    {
        /// <summary>
        /// 获取或设置供调度器按名称取消的标识。
        /// </summary>
        string Name { get; set; }

        /// <summary>
        /// 获取用于区分完成、取消等情况的当前状态。
        /// </summary>
        TaskState State { get; }

        /// <summary>
        /// 获取任务是否达到实现定义的结束条件；内置任务取消时也会返回真。
        /// </summary>
        bool IsCompleted { get; }

        /// <summary>
        /// 获取任务是否已标记取消。
        /// </summary>
        bool IsCanceled { get; }

        /// <summary>
        /// 获取任务是否报告超时状态；自然到期是否算超时由实现决定。
        /// </summary>
        bool IsTimedOut { get; }

        /// <summary>
        /// 获取最近一次记录的取消原因，可为空。
        /// </summary>
        string CancelReason { get; }

        /// <summary>
        /// 获取或设置宿主记录的起始时间；内置任务不以此属性推进时间。
        /// </summary>
        float StartTime { get; set; }

        /// <summary>
        /// 获取任务累计的秒数。
        /// </summary>
        float ElapsedTime { get; }

        /// <summary>
        /// 获取以秒为单位的时长视图；不限时的表示方式由任务实现定义。
        /// </summary>
        float Duration { get; }

        /// <summary>
        /// 请求取消任务并记录可选原因；内置任务不会因此立即离开调度队列。
        /// </summary>
        void RequestCancel(string reason = null);

        /// <summary>
        /// 以给定秒增量推进任务，可能同步调用任务回调。
        /// </summary>
        void Update(float deltaTime);

        /// <summary>
        /// 从外部标记任务完成；不等同于触发自然到期的回调。
        /// </summary>
        void Complete();
    }
}

namespace AbilityKit.Timer
{
    /// <summary>
    /// 调度任务基类。
    /// 提供公共的状态管理和取消机制。
    /// </summary>
    public abstract class ScheduledTaskBase : IScheduledTask
    {
        /// <summary>
        /// 获取或设置供调度器按名匹配的任务名称。
        /// </summary>
        public virtual string Name { get; set; }

        /// <summary>
        /// 获取或由派生类型设置最近一次记录的取消原因，可为空。
        /// </summary>
        public string CancelReason { get; protected set; }

        /// <summary>
        /// 供宿主记录起始时间；基类不使用该值计算进度。
        /// </summary>
        public float StartTime { get; set; }

        /// <summary>
        /// 表示任务已被显式取消。
        /// </summary>
        protected bool _canceled;

        /// <summary>
        /// 表示任务已被标记完成；子类也可按进度判定结束。
        /// </summary>
        protected bool _completed;

        /// <summary>
        /// 由派生类型根据标记和进度提供当前状态。
        /// </summary>
        public abstract TaskState State { get; }

        /// <summary>
        /// 由派生类型判定任务是否已结束；具体终态请查阅状态属性。
        /// </summary>
        public abstract bool IsCompleted { get; }

        /// <summary>
        /// 由派生类型提供已累计的秒数。
        /// </summary>
        public abstract float ElapsedTime { get; }

        /// <summary>
        /// 由派生类型提供以秒为单位的时长视图。
        /// </summary>
        public abstract float Duration { get; }

        /// <summary>
        /// 获取显式取消标记。
        /// </summary>
        public bool IsCanceled => _canceled;

        /// <summary>
        /// 获取当前状态是否为超时。
        /// </summary>
        public bool IsTimedOut => State == TaskState.TimedOut;

        /// <summary>
        /// 设置取消标记并替换取消原因，不移除队列项或执行回调。
        /// </summary>
        public virtual void RequestCancel(string reason = null)
        {
            _canceled = true;
            CancelReason = reason;
        }

        /// <summary>
        /// 设置完成标记，不清除已有取消标记或触发自然到期回调。
        /// </summary>
        public virtual void Complete()
        {
            _completed = true;
        }

        /// <summary>
        /// 由派生类型使用给定秒增量推进任务并处理到期行为。
        /// </summary>
        public abstract void Update(float deltaTime);
    }
}

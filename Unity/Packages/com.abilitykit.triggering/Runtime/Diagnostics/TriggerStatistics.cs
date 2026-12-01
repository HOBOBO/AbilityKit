namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 触发器统计信息
    /// </summary>
    public struct TriggerStatistics
    {

        /// <summary>
        /// 记录的事件开始派发次数。
        /// </summary>
        public int TotalTriggered;

        /// <summary>
        /// 计入统计的条件求值次数。
        /// </summary>
        public int TotalEvaluated;

        /// <summary>
        /// 计入统计的触发器执行次数。
        /// </summary>
        public int TotalExecuted;

        /// <summary>
        /// 计入统计的短路次数。
        /// </summary>
        public int TotalShortCircuited;

        /// <summary>
        /// 累计条件求值耗时；内置性能监控使用单调时钟刻度。
        /// </summary>
        public long TotalEvaluateTicks;

        /// <summary>
        /// 累计触发器执行耗时；内置性能监控使用单调时钟刻度。
        /// </summary>
        public long TotalExecuteTicks;

        /// <summary>
        /// 条件求值的平均耗时刻度；没有正的求值计数时返回零。
        /// </summary>
        public double AverageEvaluateTicks => TotalEvaluated > 0 ? (double)TotalEvaluateTicks / TotalEvaluated : 0;

        /// <summary>
        /// 触发器执行的平均耗时刻度；没有正的执行计数时返回零。
        /// </summary>
        public double AverageExecuteTicks => TotalExecuted > 0 ? (double)TotalExecuteTicks / TotalExecuted : 0;

        /// <summary>
        /// 将实例中保存的计数和累计耗时清零。
        /// </summary>
        public void Reset()
        {
            TotalTriggered = 0;
            TotalEvaluated = 0;
            TotalExecuted = 0;
            TotalShortCircuited = 0;
            TotalEvaluateTicks = 0;
            TotalExecuteTicks = 0;
        }
    }
}

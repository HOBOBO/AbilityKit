namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 描述节点状态与汇总计数；不记录执行轨迹，也不承担回滚职责。
    /// </summary>
    public readonly struct TriggerPlanExecutionResult
    {
        /// <summary>
        /// 节点的成功、跳过或失败状态。
        /// </summary>
        public readonly ETriggerPlanExecutionStatus Status;
        /// <summary>
        /// 结果携带的成功执行计数；跳过和失败工厂返回零。
        /// </summary>
        public readonly int ExecutedCount;
        /// <summary>
        /// 节点可选的跳过或失败原因；成功工厂不填写原因。
        /// </summary>
        public readonly string Reason;

        /// <summary>
        /// 表示成功，包括零计数成功。
        /// </summary>
        public bool IsSuccess => Status == ETriggerPlanExecutionStatus.Success;
        /// <summary>
        /// 表示节点被跳过，而非执行失败。
        /// </summary>
        public bool IsSkipped => Status == ETriggerPlanExecutionStatus.Skipped;
        /// <summary>
        /// 表示节点报告失败，供组合节点决定是否终止。
        /// </summary>
        public bool IsFailed => Status == ETriggerPlanExecutionStatus.Failed;

        /// <summary>
        /// 构造成功结果；调用方可以显式返回零计数。
        /// </summary>
        public static TriggerPlanExecutionResult Success(int executedCount = 1)
            => new TriggerPlanExecutionResult(ETriggerPlanExecutionStatus.Success, executedCount, null);

        /// <summary>
        /// 构造零计数的跳过结果，原因可以为空。
        /// </summary>
        public static TriggerPlanExecutionResult Skipped(string reason = null)
            => new TriggerPlanExecutionResult(ETriggerPlanExecutionStatus.Skipped, 0, reason);

        /// <summary>
        /// 构造零计数的失败结果，不携带先前已成功的动作数量。
        /// </summary>
        public static TriggerPlanExecutionResult Failed(string reason)
            => new TriggerPlanExecutionResult(ETriggerPlanExecutionStatus.Failed, 0, reason);

        /// <summary>
        /// 组合遍历的初值：零计数成功，而非跳过。
        /// </summary>
        public static TriggerPlanExecutionResult None => Success(0);

        private TriggerPlanExecutionResult(ETriggerPlanExecutionStatus status, int executedCount, string reason)
        {
            Status = status;
            ExecutedCount = executedCount;
            Reason = reason;
        }

        /// <summary>
        /// 失败覆盖非失败；两项均失败时保留左侧。两项均跳过时保留右侧，
        /// 成功与跳过合并时保留成功，两项均成功时累加计数。
        /// </summary>
        public TriggerPlanExecutionResult Merge(TriggerPlanExecutionResult other)
        {
            if (IsFailed) return this;
            if (other.IsFailed) return other;
            if (IsSkipped && other.IsSkipped) return other;
            if (IsSkipped) return other;
            if (other.IsSkipped) return this;
            return Success(ExecutedCount + other.ExecutedCount);
        }
    }
}

using System;

namespace AbilityKit.Triggering.Runtime.Behavior
{
    /// <summary>
    /// 行为执行结果
    /// </summary>
    [Serializable]
    public struct BehaviorExecutionResult
    {
        /// <summary>
        /// 结果是否报告行为执行成功。
        /// </summary>
        public bool IsSuccess { get; }
        /// <summary>
        /// 结果是否表示中断，而不是普通失败。
        /// </summary>
        public bool IsInterrupted { get; }
        /// <summary>
        /// 结果是否标记行为已完成。
        /// </summary>
        public bool IsCompleted { get; }
        /// <summary>
        /// 执行失败或中断时的可读原因，可为空。
        /// </summary>
        public string FailureReason { get; }
        /// <summary>
        /// 结果中报告的已执行项数，不表示调度间隔。
        /// </summary>
        public int ExecutedCount { get; }

        private BehaviorExecutionResult(bool success, bool interrupted, bool completed, string reason, int count)
        {
            IsSuccess = success;
            IsInterrupted = interrupted;
            IsCompleted = completed;
            FailureReason = reason;
            ExecutedCount = count;
        }

        /// <summary>
        /// 创建带给定计数的成功结果。
        /// </summary>
        public static BehaviorExecutionResult Success(int count = 0) => 
            new BehaviorExecutionResult(true, false, false, null, count);

        /// <summary>
        /// 创建成功且标记为完成的结果。
        /// </summary>
        public static BehaviorExecutionResult Completed() => 
            new BehaviorExecutionResult(true, false, true, null, 0);

        /// <summary>
        /// 创建附带原因的中断结果。
        /// </summary>
        public static BehaviorExecutionResult Interrupted(string reason) => 
            new BehaviorExecutionResult(false, true, false, reason ?? "Unknown", 0);

        /// <summary>
        /// 创建未标记为中断的普通失败结果。
        /// </summary>
        public static BehaviorExecutionResult Failure(string reason) => 
            new BehaviorExecutionResult(false, false, false, reason ?? "Unknown", 0);
    }

    /// <summary>
    /// 行为状态枚举
    /// </summary>
    public enum EBehaviorState
    {
        /// <summary>
        /// 尚未进入运行状态。
        /// </summary>
        Idle,
        /// <summary>
        /// 当前可由增量推进。
        /// </summary>
        Running,
        /// <summary>
        /// 暂时停止后续推进。
        /// </summary>
        Paused,
        /// <summary>
        /// 已达到正常结束状态。
        /// </summary>
        Completed,
        /// <summary>
        /// 已因中断结束行为。
        /// </summary>
        Interrupted,
    }

    /// <summary>
    /// 行为快照（用于网络同步）
    /// </summary>
    [Serializable]
    public class BehaviorSnapshot
    {
        /// <summary>
        /// 捕获时所关联的触发器标识。
        /// </summary>
        public int TriggerId { get; set; }
        /// <summary>
        /// 用于识别应消费该快照的行为类型。
        /// </summary>
        public int BehaviorTypeId { get; set; }
        /// <summary>
        /// 捕获时累计的毫秒数。
        /// </summary>
        public long ElapsedMs { get; set; }
        /// <summary>
        /// 捕获时已记录的执行次数。
        /// </summary>
        public int ExecutionCount { get; set; }
        /// <summary>
        /// 捕获时的行为生命周期状态。
        /// </summary>
        public EBehaviorState State { get; set; }
        /// <summary>
        /// 具体行为可附带的恢复数据，不是通用执行树进度。
        /// </summary>
        public byte[] CustomData { get; set; }
    }
}

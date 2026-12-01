#nullable enable

using System;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 记录管线的完成、中断或失败状态，以及最后一个完整阶段的输出。
    /// </summary>
    public struct DataflowResult<TOutput>
    {
        private readonly int _failedProcessorIndex;

        /// <summary>
        /// 未中断且未记录异常时为真；默认结果等同于完成零个阶段。
        /// </summary>
        public bool IsSuccess => !IsAborted && !HasError;

        /// <summary>
        /// 此次结果是否被标为中断；它不读取上下文的当前状态。
        /// </summary>
        public bool IsAborted { get; }

        /// <summary>
        /// 是否记录了执行异常。
        /// </summary>
        public bool HasError => Error != null;

        /// <summary>
        /// 执行时捕获的异常；无异常时为 null。
        /// </summary>
        public Exception? Error { get; }

        /// <summary>
        /// 最后一个完整阶段的输出；没有完整阶段时由管线返回类型默认值。
        /// </summary>
        public TOutput Output { get; }

        /// <summary>
        /// 已正常返回的顶层处理器数量；组合内部的子阶段不单独计数。
        /// </summary>
        public int ProcessedCount { get; }

        /// <summary>
        /// 失败处理器的零基索引；非失败结果或未提供索引时为 -1。
        /// </summary>
        public int FailedProcessorIndex => HasError ? _failedProcessorIndex : -1;

        /// <summary>
        /// 失败处理器名称；没有失败处理器或其名称无法取得时为 null。
        /// </summary>
        public string? FailedProcessorName { get; }

        /// <summary>
        /// 从给定的状态和输出构建结果；无异常时忽略失败处理器索引与名称。
        /// </summary>
        public DataflowResult(
            TOutput output,
            int processedCount,
            bool aborted = false,
            Exception? error = null,
            int failedProcessorIndex = -1,
            string? failedProcessorName = null)
        {
            Output = output;
            ProcessedCount = processedCount;
            IsAborted = aborted;
            Error = error;
            _failedProcessorIndex = error == null ? -1 : failedProcessorIndex;
            FailedProcessorName = error == null ? null : failedProcessorName;
        }

        /// <summary>
        /// 创建成功结果，保留指定输出和完成数量。
        /// </summary>
        public static DataflowResult<TOutput> Success(TOutput output, int processedCount)
        {
            return new DataflowResult<TOutput>(output, processedCount);
        }

        /// <summary>
        /// 创建无异常的中断结果，保留中断前已返回的输出和完成数量。
        /// </summary>
        public static DataflowResult<TOutput> Aborted(TOutput output, int processedCount)
        {
            return new DataflowResult<TOutput>(output, processedCount, aborted: true);
        }

        /// <summary>
        /// 创建失败结果，保留异常和已完成阶段的输出；不接受空异常。
        /// </summary>
        public static DataflowResult<TOutput> Failure(
            Exception ex,
            TOutput output,
            int processedCount,
            int failedProcessorIndex = -1,
            string? failedProcessorName = null)
        {
            if (ex == null) throw new ArgumentNullException(nameof(ex));
            return new DataflowResult<TOutput>(
                output,
                processedCount,
                error: ex,
                failedProcessorIndex: failedProcessorIndex,
                failedProcessorName: failedProcessorName);
        }
    }
}

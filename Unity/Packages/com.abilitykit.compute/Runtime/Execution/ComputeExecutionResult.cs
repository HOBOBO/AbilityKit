#nullable enable

namespace AbilityKit.Compute
{
    /// <summary>
    /// 描述整个后端链的执行结论及最后一次尝试。
    /// </summary>
    public readonly struct ComputeExecutionResult
    {
        /// <summary>
        /// 记录后端链的成功标记、尝试次数和末次诊断。
        /// </summary>
        public ComputeExecutionResult(bool succeeded, int attemptCount, in ComputeAttempt lastAttempt)
        {
            Succeeded = succeeded;
            AttemptCount = attemptCount;
            LastAttempt = lastAttempt;
        }

        /// <summary>
        /// 获取后端链是否接受了输出；调用方应以此决定是否消费缓冲区。
        /// </summary>
        public bool Succeeded { get; }

        /// <summary>
        /// 获取已尝试的后端数量，包括探测后不可用的后端。
        /// </summary>
        public int AttemptCount { get; }

        /// <summary>
        /// 获取最后一次尝试；空链返回标识为 <c>compute.none</c> 的拒绝诊断，不计为一次尝试。
        /// </summary>
        public ComputeAttempt LastAttempt { get; }

        /// <summary>
        /// 获取末次诊断标识；失败时不代表存在已接受输出的后端。
        /// </summary>
        public string? BackendId => LastAttempt.BackendId;
    }
}

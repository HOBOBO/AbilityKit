#nullable enable

using System;

namespace AbilityKit.Compute
{
    /// <summary>
    /// 记录单个后端的尝试状态，不持有输入或输出缓冲区。
    /// </summary>
    /// <remarks>
    /// 通过工厂方法创建有效记录。默认结构体虽有零值状态，但没有后端标识，不能作为有效的成功记录。
    /// </remarks>
    public readonly struct ComputeAttempt
    {
        private ComputeAttempt(
            string backendId,
            ComputeAttemptOutcome outcome,
            string? reason,
            Exception? exception)
        {
            BackendId = backendId;
            Outcome = outcome;
            Reason = reason;
            Exception = exception;
        }

        /// <summary>
        /// 获取工厂方法写入的后端标识。
        /// </summary>
        public string BackendId { get; }

        /// <summary>
        /// 获取本次尝试的状态。
        /// </summary>
        public ComputeAttemptOutcome Outcome { get; }

        /// <summary>
        /// 获取可选的诊断原因；不作为程序分支依据。
        /// </summary>
        public string? Reason { get; }

        /// <summary>
        /// 获取后端故障或验证异常的诊断对象（若有）。
        /// </summary>
        public Exception? Exception { get; }

        /// <summary>
        /// 判断状态是否为成功；此属性不校验后端标识。
        /// </summary>
        public bool Succeeded => Outcome == ComputeAttemptOutcome.Succeeded;

        /// <summary>
        /// 创建指定后端的成功记录。
        /// </summary>
        public static ComputeAttempt Success(string backendId)
        {
            return new ComputeAttempt(RequireBackendId(backendId), ComputeAttemptOutcome.Succeeded, null, null);
        }

        /// <summary>
        /// 记录后端当前不可用及可选原因。
        /// </summary>
        public static ComputeAttempt Unavailable(string backendId, string? reason = null)
        {
            return new ComputeAttempt(RequireBackendId(backendId), ComputeAttemptOutcome.Unavailable, reason, null);
        }

        /// <summary>
        /// 记录后端拒绝本次请求及可选原因。
        /// </summary>
        public static ComputeAttempt Declined(string backendId, string? reason = null)
        {
            return new ComputeAttempt(RequireBackendId(backendId), ComputeAttemptOutcome.Declined, reason, null);
        }

        /// <summary>
        /// 记录无效输出，并可附带验证原因或异常。
        /// </summary>
        public static ComputeAttempt InvalidOutput(
            string backendId,
            string? reason = null,
            Exception? exception = null)
        {
            return new ComputeAttempt(
                RequireBackendId(backendId),
                ComputeAttemptOutcome.InvalidOutput,
                reason,
                exception);
        }

        /// <summary>
        /// 记录后端故障；异常必填，异常消息作为诊断原因。
        /// </summary>
        public static ComputeAttempt Faulted(string backendId, Exception exception)
        {
            if (exception == null)
            {
                throw new ArgumentNullException(nameof(exception));
            }

            return new ComputeAttempt(RequireBackendId(backendId), ComputeAttemptOutcome.Faulted, exception.Message, exception);
        }

        private static string RequireBackendId(string backendId)
        {
            if (string.IsNullOrWhiteSpace(backendId))
            {
                throw new ArgumentException("A backend id is required.", nameof(backendId));
            }

            return backendId;
        }
    }
}

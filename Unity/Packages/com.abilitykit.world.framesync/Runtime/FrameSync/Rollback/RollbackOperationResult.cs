using System;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 标识协调器发布的回滚操作类别。
    /// </summary>
    public enum RollbackOperationKind
    {
        /// <summary>
        /// 捕获各提供器的检查点载荷。
        /// </summary>
        Capture = 0,
        /// <summary>
        /// 将检查点写入回滚缓冲区。
        /// </summary>
        Store = 1,
        /// <summary>
        /// 根据检查点恢复提供器状态。
        /// </summary>
        Restore = 2,
        /// <summary>
        /// 清空回滚快照历史。
        /// </summary>
        Clear = 3
    }

    /// <summary>
    /// 描述单次回滚操作的结果或拒绝原因。
    /// </summary>
    public enum RollbackOperationStatus
    {
        /// <summary>
        /// 操作已完成。
        /// </summary>
        Succeeded = 0,
        /// <summary>
        /// 缓冲区未保留目标帧的检查点。
        /// </summary>
        SnapshotNotFound = 1,
        /// <summary>
        /// 检查点包络版本不受当前实现支持。
        /// </summary>
        UnsupportedVersion = 2,
        /// <summary>
        /// 检查点和已登记提供器无法匹配。
        /// </summary>
        ProviderMissing = 3,
        /// <summary>
        /// 提供器导出、预检或导入失败。
        /// </summary>
        ProviderFailed = 4,
        /// <summary>
        /// 操作失败且不属于其他明确结果类别。
        /// </summary>
        Failed = 5,
        /// <summary>
        /// 请求早于已生效的最早可恢复帧，未进入 Provider 预检或导入。
        /// </summary>
        BeforeRestoreFloor = 6
    }

    /// <summary>
    /// 保存协调器回滚操作的诊断信息；它不是世界状态或检查点。
    /// </summary>
    public readonly struct RollbackOperationResult
    {
        /// <summary>
        /// 发生的回滚操作类别。
        /// </summary>
        public readonly RollbackOperationKind Kind;
        /// <summary>
        /// 操作结果或失败分类。
        /// </summary>
        public readonly RollbackOperationStatus Status;
        /// <summary>
        /// 本次操作关联的模拟帧。
        /// </summary>
        public readonly FrameIndex Frame;
        /// <summary>
        /// 已知的相关提供器键；未指定时为零。
        /// </summary>
        public readonly int ProviderKey;
        /// <summary>
        /// 操作报告的提供器数量，未计数时为零。
        /// </summary>
        public readonly int ProviderCount;
        /// <summary>
        /// 操作报告的提供器载荷总字节数，不含包络开销。
        /// </summary>
        public readonly int PayloadBytes;
        /// <summary>
        /// 可选的失败或诊断说明。
        /// </summary>
        public readonly string Message;
        /// <summary>
        /// 可选的原始异常，供诊断定位。
        /// </summary>
        public readonly Exception Exception;

        /// <summary>
        /// 组合本次操作的分类、帧号、统计和错误信息，不执行操作。
        /// </summary>
        public RollbackOperationResult(
            RollbackOperationKind kind,
            RollbackOperationStatus status,
            FrameIndex frame,
            int providerKey = 0,
            int providerCount = 0,
            int payloadBytes = 0,
            string message = null,
            Exception exception = null)
        {
            Kind = kind;
            Status = status;
            Frame = frame;
            ProviderKey = providerKey;
            ProviderCount = providerCount;
            PayloadBytes = payloadBytes;
            Message = message;
            Exception = exception;
        }

        /// <summary>
        /// 仅当结果状态为成功时返回真。
        /// </summary>
        public bool IsSuccess => Status == RollbackOperationStatus.Succeeded;

        /// <summary>
        /// 创建附带可选计数和载荷大小的成功结果。
        /// </summary>
        public static RollbackOperationResult Success(
            RollbackOperationKind kind,
            FrameIndex frame,
            int providerCount = 0,
            int payloadBytes = 0)
        {
            return new RollbackOperationResult(kind, RollbackOperationStatus.Succeeded, frame, providerCount: providerCount, payloadBytes: payloadBytes);
        }

        /// <summary>
        /// 创建带指定状态、描述及可选异常的结果；不会抛出传入的异常。
        /// </summary>
        public static RollbackOperationResult Failure(
            RollbackOperationKind kind,
            RollbackOperationStatus status,
            FrameIndex frame,
            string message,
            int providerKey = 0,
            Exception exception = null)
        {
            return new RollbackOperationResult(kind, status, frame, providerKey: providerKey, message: message, exception: exception);
        }

        /// <summary>
        /// 格式化操作类别、状态、帧号和计数等诊断内容，不序列化异常对象。
        /// </summary>
        public override string ToString()
        {
            return $"RollbackOperationResult(kind={Kind}, status={Status}, frame={Frame.Value}, providerKey={ProviderKey}, providerCount={ProviderCount}, payloadBytes={PayloadBytes}, message={Message})";
        }
    }
}

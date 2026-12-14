namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 标识宿主生命周期阶段的失败原因；是否成功仍以结果的成功标志为准。
    /// </summary>
    public enum BattleHostLifecycleErrorCode
    {
        /// <summary>
        /// 没有具体阶段错误；例如初始快照失败未提供错误码时也可能出现。
        /// </summary>
        None = 0,
        /// <summary>
        /// 状态已初始化，本次启动未执行。
        /// </summary>
        AlreadyStarted = 1,
        /// <summary>
        /// 创建宿主阶段失败。
        /// </summary>
        CreateHostFailed = 2,
        /// <summary>
        /// 解析宿主运行时失败。
        /// </summary>
        RuntimeNotResolved = 3,
        /// <summary>
        /// 运行时未满足启动前置条件。
        /// </summary>
        RuntimeNotReadyForStart = 4,
        /// <summary>
        /// 运行时启动阶段未成功。
        /// </summary>
        StartRuntimeRejected = 5,
        /// <summary>
        /// 准备快照提供者阶段失败。
        /// </summary>
        SnapshotProviderNotResolved = 6,
        /// <summary>
        /// 启动定时推进阶段失败。
        /// </summary>
        TimerStartFailed = 7,
        /// <summary>
        /// 执行停止清理时发生异常。
        /// </summary>
        StopFailed = 8,
        /// <summary>
        /// 没有提供启动上下文。
        /// </summary>
        InvalidContext = 9
    }

    /// <summary>
    /// 保存启动或停止结果及诊断信息；默认值不表示成功。
    /// </summary>
    public readonly struct BattleHostLifecycleResult
    {
        /// <summary>
        /// 此次操作是否报告成功。
        /// </summary>
        public readonly bool Succeeded;
        /// <summary>
        /// 报告的错误分类，不能代替成功标志。
        /// </summary>
        public readonly BattleHostLifecycleErrorCode ErrorCode;
        /// <summary>
        /// 附带的诊断文本；工厂方法将空引用归一为空字符串。
        /// </summary>
        public readonly string Message;

        private BattleHostLifecycleResult(bool succeeded, BattleHostLifecycleErrorCode errorCode, string message)
        {
            Succeeded = succeeded;
            ErrorCode = errorCode;
            Message = message ?? string.Empty;
        }

        /// <summary>
        /// 构造成功结果，可携带额外诊断文本。
        /// </summary>
        public static BattleHostLifecycleResult Success(string message = "")
        {
            return new BattleHostLifecycleResult(true, BattleHostLifecycleErrorCode.None, message);
        }

        /// <summary>
        /// 构造失败结果，原样保留传入的错误分类。
        /// </summary>
        public static BattleHostLifecycleResult Fail(BattleHostLifecycleErrorCode errorCode, string message = "")
        {
            return new BattleHostLifecycleResult(false, errorCode, message);
        }

        /// <summary>
        /// 返回固定成功文本，失败时返回错误码和诊断文本。
        /// </summary>
        public override string ToString()
        {
            return Succeeded ? "Success" : $"{ErrorCode}: {Message}";
        }
    }
}

namespace AbilityKit.Ability.Flow
{
    /// <summary>
    /// 描述节点或整次流程运行的生命周期与推进结果。
    /// </summary>
    public enum FlowStatus
    {
        /// <summary>
        /// 流程尚未启动。
        /// </summary>
        NotStarted = 0,
        /// <summary>
        /// 本次推进尚未结束流程，需要后续推进或唤醒。
        /// </summary>
        Running = 1,
        /// <summary>
        /// 流程正常结束，结果为成功。
        /// </summary>
        Succeeded = 2,
        /// <summary>
        /// 流程以失败结束。
        /// </summary>
        Failed = 3,
        /// <summary>
        /// 流程以取消状态结束。
        /// </summary>
        Canceled = 4
    }
}

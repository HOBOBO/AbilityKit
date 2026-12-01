namespace AbilityKit.Compute
{
    /// <summary>
    /// 区分单个后端的执行结论，以便定位回退原因。
    /// </summary>
    public enum ComputeAttemptOutcome
    {
        /// <summary>
        /// 后端完成请求；若配置了验证器，后端链仍需检查输出。
        /// </summary>
        Succeeded = 0,

        /// <summary>
        /// 当前环境或后端状态不允许执行。
        /// </summary>
        Unavailable = 1,

        /// <summary>
        /// 后端未接收本次请求，例如批量大小未达到执行条件。
        /// </summary>
        Declined = 2,

        /// <summary>
        /// 输出未通过验证，或验证过程发生异常。
        /// </summary>
        InvalidOutput = 3,

        /// <summary>
        /// 后端探测、执行或返回的诊断不符合契约。
        /// </summary>
        Faulted = 4
    }
}

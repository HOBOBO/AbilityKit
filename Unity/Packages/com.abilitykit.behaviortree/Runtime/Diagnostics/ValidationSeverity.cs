namespace AbilityKit.BehaviorTree.Diagnostics
{
    /// <summary>
    /// 区分校验诊断是否阻止当前构建流程。
    /// </summary>
    public enum ValidationSeverity
    {
        /// <summary>
        /// 错误级别；存在此类诊断时构建结果不提供可运行定义。
        /// </summary>
        Error = 0,
        /// <summary>
        /// 警告级别；供调用方提示，不单独导致构建失败。
        /// </summary>
        Warning = 1,
    }
}

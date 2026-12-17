namespace AbilityKit.BehaviorTree.Diagnostics
{
    /// <summary>
    /// 记录一条结构化校验诊断，供调用方按严重程度处理或定位到定义中的具体位置。
    /// </summary>
    public sealed class ValidationDiagnostic
    {
        /// <summary>
        /// 诊断的机器可读标识，用于区分校验规则。
        /// </summary>
        public string Code { get; }
        /// <summary>
        /// 诊断严重程度，供构建流程判断是否阻止后续执行。
        /// </summary>
        public ValidationSeverity Severity { get; }
        /// <summary>
        /// 供调用方显示的可读问题描述。
        /// </summary>
        public string Message { get; }
        /// <summary>
        /// 关联的节点标识；无法定位到具体节点时为空。
        /// </summary>
        public string? NodeId { get; }
        /// <summary>
        /// 关联的节点配置属性名；不涉及具体属性时为空。
        /// </summary>
        public string? PropertyName { get; }
        /// <summary>
        /// 关联的黑板键名；不涉及具体键时为空。
        /// </summary>
        public string? BlackboardKey { get; }

        /// <summary>
        /// 创建诊断并按需关联节点、属性或黑板键；空诊断码和空消息引用归一为空字符串。
        /// </summary>
        public ValidationDiagnostic(
            string code,
            ValidationSeverity severity,
            string message,
            string? nodeId = null,
            string? propertyName = null,
            string? blackboardKey = null)
        {
            Code = code ?? "";
            Severity = severity;
            Message = message ?? "";
            NodeId = nodeId;
            PropertyName = propertyName;
            BlackboardKey = blackboardKey;
        }

    }
}

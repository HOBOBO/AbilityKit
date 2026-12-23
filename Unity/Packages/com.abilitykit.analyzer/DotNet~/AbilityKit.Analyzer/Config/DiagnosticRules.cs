using Microsoft.CodeAnalysis;

namespace AbilityKit.Analyzer
{
    public static class DiagnosticRules
    {
        public static readonly DiagnosticDescriptor ForbiddenNamespaceRule = new DiagnosticDescriptor(
            id: DiagnosticIds.ForbiddenNamespaceAnalyzerRuleId,
            title: "Forbidden namespace",
            messageFormat: "Forbidden namespace '{0}' in assembly '{1}'",
            category: "AbilityKit.Framework",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ForbiddenAssemblyRule = new DiagnosticDescriptor(
            id: DiagnosticIds.ForbiddenAssemblyAnalyzerRuleId,
            title: "Forbidden assembly",
            messageFormat: "Forbidden assembly '{0}' in assembly '{1}'",
            category: "AbilityKit.Framework",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor UnmatchedConstraintPackageRule = new DiagnosticDescriptor(
            id: DiagnosticIds.UnmatchedConstraintPackageRuleId,
            title: "Unmatched constraint",
            messageFormat: "Constraint package '{0}' not found",
            category: "AbilityKit.Maintainability",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: false);

        public static readonly DiagnosticDescriptor PartialConfigTableFactoryRule = new DiagnosticDescriptor(
            id: DiagnosticIds.PartialConfigTableFactoryRuleId,
            title: "Incomplete config table factories",
            messageFormat: "ConfigTableDefinition must provide both DTO and entry table factories, or neither",
            category: "AbilityKit.Configuration",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// 同一执行内的上下文派生必须保留未替换的执行服务。
        /// </summary>
        public static readonly DiagnosticDescriptor PreferExecCtxDerivationRule = new DiagnosticDescriptor(
            id: DiagnosticIds.PreferExecCtxDerivationRuleId,
            title: "Use execution context derivation",
            messageFormat: "Derive the existing ExecCtx with WithBlackboards or WithExecutionScope instead of copying its fields",
            category: "AbilityKit.Triggering",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// 普通计划应走具备装配检查的正式注册入口；底层注册仍是有效扩展点。
        /// </summary>
        public static readonly DiagnosticDescriptor PreferRegisterPlanRule = new DiagnosticDescriptor(
            id: DiagnosticIds.PreferRegisterPlanRuleId,
            title: "Use plan registration",
            messageFormat: "Use RegisterPlan for a PlannedTrigger registered with its own plan phase and priority",
            category: "AbilityKit.Triggering",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}

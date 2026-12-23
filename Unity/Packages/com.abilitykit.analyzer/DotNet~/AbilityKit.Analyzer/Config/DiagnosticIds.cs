namespace AbilityKit.Analyzer
{
    public static class DiagnosticIds
    {
        public const string ForbiddenNamespaceAnalyzerRuleId = "AK1001";

        public const string ForbiddenAssemblyAnalyzerRuleId = "AK1002";

        public const string UnmatchedConstraintPackageRuleId = "AK1003";

        public const string PartialConfigTableFactoryRuleId = "AK1004";

        /// <summary>
        /// 已有执行上下文的手写派生。
        /// </summary>
        public const string PreferExecCtxDerivationRuleId = "AK1005";

        /// <summary>
        /// 可以直接使用正式计划注册入口的低层注册。
        /// </summary>
        public const string PreferRegisterPlanRuleId = "AK1006";
    }
}

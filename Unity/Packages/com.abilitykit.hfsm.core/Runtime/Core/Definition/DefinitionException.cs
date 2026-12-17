#nullable enable
using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 表示状态机定义未通过结构或语义校验。
    /// </summary>
    public sealed class DefinitionException : InvalidOperationException
    {
        /// <summary>
        /// 保留问题列表引用，并用首项问题构造异常消息；空引用按空列表处理。
        /// </summary>
        public DefinitionException(IReadOnlyList<ValidationIssue> issues)
            : base(BuildMessage(issues))
        {
            Issues = issues ?? Array.Empty<ValidationIssue>();
        }

        /// <summary>
        /// 返回校验发现的问题列表，不复制原列表。
        /// </summary>
        public IReadOnlyList<ValidationIssue> Issues { get; }

        private static string BuildMessage(IReadOnlyList<ValidationIssue>? issues)
        {
            if (issues == null || issues.Count == 0) return "The HFSM definition is invalid.";
            return $"The HFSM definition is invalid: {issues[0]}";
        }
    }
}

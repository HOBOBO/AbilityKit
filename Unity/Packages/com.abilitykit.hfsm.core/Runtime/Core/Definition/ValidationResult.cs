#nullable enable
using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 保存一次定义校验的问题清单。
    /// </summary>
    public sealed class ValidationResult
    {
        internal ValidationResult(List<ValidationIssue> issues)
        {
            Issues = issues.AsReadOnly();
        }

        /// <summary>
        /// 问题清单为空时表示定义通过校验。
        /// </summary>
        public bool IsValid => Issues.Count == 0;

        /// <summary>
        /// 返回由校验器生成的只读问题列表。
        /// </summary>
        public IReadOnlyList<ValidationIssue> Issues { get; }
    }
}

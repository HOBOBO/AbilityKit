#nullable enable
using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Definition
{
    /// <summary>
    /// 描述单项定义校验问题，包括规则、位置和原因。
    /// </summary>
    public sealed class ValidationIssue
    {
        /// <summary>
        /// 保存规则、位置和说明；空引用归一为空字符串。
        /// </summary>
        public ValidationIssue(string code, string path, string message)
        {
            Code = code ?? string.Empty;
            Path = path ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>
        /// 标识产生问题的校验规则。
        /// </summary>
        public string Code { get; }

        /// <summary>
        /// 指向有问题条目的定义路径。
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// 返回校验发现的问题说明。
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// 将规则、路径和说明拼接成人可读的诊断文本。
        /// </summary>
        public override string ToString() => $"{Code} at {Path}: {Message}";
    }
}

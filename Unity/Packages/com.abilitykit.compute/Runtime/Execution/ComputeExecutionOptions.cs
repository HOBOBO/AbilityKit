#nullable enable

using System;

namespace AbilityKit.Compute
{
    /// <summary>
    /// 为一次请求指定稳定的操作标识和可选的后端分批提示。
    /// </summary>
    public readonly struct ComputeExecutionOptions
    {
        /// <summary>
        /// 创建执行选项；操作标识不能为空或空白，分批提示不得为负值。
        /// </summary>
        public ComputeExecutionOptions(
            string operationId,
            int innerLoopBatchCount = 0)
        {
            if (string.IsNullOrWhiteSpace(operationId))
            {
                throw new ArgumentException("A stable operation id is required.", nameof(operationId));
            }

            if (innerLoopBatchCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(innerLoopBatchCount));
            }

            OperationId = operationId;
            InnerLoopBatchCount = innerLoopBatchCount;
        }

        /// <summary>
        /// 获取诊断使用的操作标识；默认结构体没有标识，不能提交给后端链。
        /// </summary>
        public string? OperationId { get; }

        /// <summary>
        /// 获取可由后端采纳的分批大小提示；零表示使用后端默认配置。
        /// </summary>
        public int InnerLoopBatchCount { get; }
    }
}

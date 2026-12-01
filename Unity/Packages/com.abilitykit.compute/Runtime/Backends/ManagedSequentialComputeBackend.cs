#nullable enable

using System;

namespace AbilityKit.Compute
{
    /// <summary>
    /// 逐元素执行可移植内核的托管基准后端，只在显式配置后参与计算。
    /// </summary>
    public sealed class ManagedSequentialComputeBackend : IComputeBackend
    {
        /// <summary>
        /// 默认后端标识。
        /// </summary>
        public const string DefaultId = "abilitykit.compute.managed-sequential";

        /// <summary>
        /// 使用非空的稳定标识创建顺序后端。
        /// </summary>
        public ManagedSequentialComputeBackend(string id = DefaultId)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("A backend id is required.", nameof(id));
            }

            Id = id;
        }

        /// <summary>
        /// 获取构造时指定的后端标识。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 顺序后端不要求平台加速能力，始终可用。
        /// </summary>
        public bool IsAvailable => true;

        /// <summary>
        /// 在调用线程上按下标递增顺序计算前 <paramref name="count"/> 项。
        /// </summary>
        /// <remarks>
        /// 不采纳请求的分批大小提示。内核抛出异常时记录故障，不恢复已写入的输出。
        /// </remarks>
        public ComputeAttempt Execute<TKernel, TInput, TOutput>(
            TKernel kernel,
            TInput[] inputs,
            TOutput[] outputs,
            int count,
            in ComputeExecutionOptions options)
            where TKernel : struct, IComputeKernel<TInput, TOutput>
            where TInput : unmanaged
            where TOutput : unmanaged
        {
            try
            {
                for (var index = 0; index < count; index++)
                {
                    outputs[index] = kernel.Execute(in inputs[index]);
                }

                return ComputeAttempt.Success(Id);
            }
            catch (Exception exception)
            {
                return ComputeAttempt.Faulted(Id, exception);
            }
        }
    }
}

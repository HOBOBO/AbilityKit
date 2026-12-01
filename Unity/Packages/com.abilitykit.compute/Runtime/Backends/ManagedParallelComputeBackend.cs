#nullable enable

using System;
using System.Threading.Tasks;

namespace AbilityKit.Compute
{
    /// <summary>
    /// 使用线程池并行执行可移植内核，只在显式配置后参与计算。
    /// </summary>
    public sealed class ManagedParallelComputeBackend : IComputeBackend
    {
        /// <summary>
        /// 默认后端标识。
        /// </summary>
        public const string DefaultId = "abilitykit.compute.managed-parallel";

        /// <summary>
        /// 默认并行门槛，以元素个数计。
        /// </summary>
        public const int DefaultMinimumItemCount = 128;

        private readonly int _minimumItemCount;
        private readonly int _maximumDegreeOfParallelism;

        /// <summary>
        /// 配置并行门槛、并行度上限及后端标识。
        /// </summary>
        /// <param name="minimumItemCount">小于此元素数量时拒绝执行；零表示不设门槛。</param>
        /// <param name="maximumDegreeOfParallelism">并行度上限；零沿用运行时默认配置。</param>
        /// <param name="id">后端的非空稳定标识。</param>
        public ManagedParallelComputeBackend(
            int minimumItemCount = DefaultMinimumItemCount,
            int maximumDegreeOfParallelism = 0,
            string id = DefaultId)
        {
            if (minimumItemCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(minimumItemCount));
            }

            if (maximumDegreeOfParallelism < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumDegreeOfParallelism));
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("A backend id is required.", nameof(id));
            }

            _minimumItemCount = minimumItemCount;
            _maximumDegreeOfParallelism = maximumDegreeOfParallelism;
            Id = id;
        }

        /// <summary>
        /// 获取构造时指定的后端标识。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 判断运行时可用处理器数量是否大于一。
        /// </summary>
        public bool IsAvailable => Environment.ProcessorCount > 1;

        /// <summary>
        /// 达到并行条件时并发计算前 <paramref name="count"/> 项；否则报告不可用或拒绝。
        /// </summary>
        /// <remarks>
        /// 不保证元素执行顺序，也不采纳请求的分批大小提示。故障时不恢复已写入的输出。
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
            if (!IsAvailable)
            {
                return ComputeAttempt.Unavailable(Id, "The runtime exposes only one processor.");
            }

            if (count < _minimumItemCount)
            {
                return ComputeAttempt.Declined(Id, "The batch is below the configured parallel threshold.");
            }

            try
            {
                var parallelOptions = new ParallelOptions();
                if (_maximumDegreeOfParallelism > 0)
                {
                    parallelOptions.MaxDegreeOfParallelism = _maximumDegreeOfParallelism;
                }

                Parallel.For(0, count, parallelOptions, index =>
                {
                    outputs[index] = kernel.Execute(in inputs[index]);
                });
                return ComputeAttempt.Success(Id);
            }
            catch (Exception exception)
            {
                return ComputeAttempt.Faulted(Id, exception);
            }
        }
    }
}

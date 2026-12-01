using System;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 将固定顺序的子处理器组合为管线中的单个阶段。
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    /// <typeparam name="TOutput">输出类型</typeparam>
    public class CompositeProcessor<TInput, TOutput> : DataflowProcessor<TInput, TOutput>
    {
        private readonly IDataflowProcessor<TInput, TOutput>[] _processors;

        /// <summary>
        /// 浅复制构造数组并保留其顺序；不接受空引用数组或空成员，允许零成员。
        /// </summary>
        public CompositeProcessor(params IDataflowProcessor<TInput, TOutput>[] processors)
        {
            if (processors == null) throw new ArgumentNullException(nameof(processors));
            for (var i = 0; i < processors.Length; i++)
            {
                if (processors[i] == null)
                    throw new ArgumentException("Composite processors cannot contain null entries.", nameof(processors));
            }

            _processors = (IDataflowProcessor<TInput, TOutput>[])processors.Clone();
        }

        /// <summary>
        /// 顺序执行子处理器，仅在输出匹配输入类型时回灌；发现中断后不再启动新的子处理器。
        /// </summary>
        /// <remarks>
        /// 正常返回最后一个已执行子处理器的输出；未执行时返回缺省值。
        /// 子处理器异常向调用方传播，不回滚已发生的副作用。
        /// </remarks>
        protected override TOutput OnProcess(TInput input, IDataflowContext context)
        {
            TOutput current = default;
            foreach (var processor in _processors)
            {
                if (context.IsAborted)
                {
                    break;
                }

                current = processor.Process(input, context);
                if (current is TInput nextInput)
                {
                    input = nextInput;
                }
            }
            return current;
        }
    }
}

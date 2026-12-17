using System;
using System.Collections.Generic;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 数据流管线接口
    /// 定义数据处理流水线的行为
    /// </summary>
    public interface IDataflowPipeline
    {
        /// <summary>
        /// 管线名称
        /// </summary>
        string Name { get; }

        /// <summary>
        /// 处理器数量
        /// </summary>
        int ProcessorCount { get; }

        /// <summary>
        /// 是否为空
        /// </summary>
        bool IsEmpty { get; }
    }

    /// <summary>
    /// 泛型数据流管线接口
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    /// <typeparam name="TOutput">输出类型</typeparam>
    public interface IDataflowPipeline<TInput, TOutput> : IDataflowPipeline
    {
        /// <summary>
        /// 执行管线
        /// </summary>
        DataflowResult<TOutput> Execute(TInput input, IDataflowContext context);

        /// <summary>
        /// 添加处理器
        /// </summary>
        IDataflowPipeline<TInput, TOutput> AddProcessor(IDataflowProcessor<TInput, TOutput> processor);

        /// <summary>
        /// 添加多个处理器
        /// </summary>
        IDataflowPipeline<TInput, TOutput> AddProcessors(params IDataflowProcessor<TInput, TOutput>[] processors);

        /// <summary>
        /// 在指定位置插入处理器
        /// </summary>
        IDataflowPipeline<TInput, TOutput> InsertProcessor(int index, IDataflowProcessor<TInput, TOutput> processor);

        /// <summary>
        /// 移除处理器
        /// </summary>
        bool RemoveProcessor(int index);

        /// <summary>
        /// 清空所有处理器
        /// </summary>
        void Clear();

        /// <summary>
        /// 获取处理器
        /// </summary>
        IDataflowProcessor<TInput, TOutput> GetProcessor(int index);
    }

    /// <summary>
    /// 数据流管线
    /// 支持链式处理器的数据处理流水线
    /// </summary>
    /// <typeparam name="TInput">输入数据类型</typeparam>
    /// <typeparam name="TOutput">输出数据类型</typeparam>
    public class DataflowPipeline<TInput, TOutput> : IDataflowPipeline<TInput, TOutput>
    {
        private readonly List<IDataflowProcessor<TInput, TOutput>> _processors = new List<IDataflowProcessor<TInput, TOutput>>();
#nullable enable annotations
        private volatile IDataflowProcessor<TInput, TOutput>[]? _processorSnapshot;
#nullable restore annotations

        /// <summary>
        /// 返回创建时指定的名称；未指定时由输入和输出类型的简单名称组成。
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 返回当前配置的处理器数量，不是正在执行的处理器快照长度。
        /// </summary>
        public int ProcessorCount => _processors.Count;

        /// <summary>
        /// 表示当前配置未包含任何处理器。
        /// </summary>
        public bool IsEmpty => _processors.Count == 0;

        /// <summary>
        /// 创建数据流管线
        /// </summary>
        public DataflowPipeline(string name = null)
        {
            Name = name ?? typeof(TInput).Name + "->" + typeof(TOutput).Name;
        }

        /// <summary>
        /// 按本次执行开始时的处理器顺序推进，并在中断或失败时保留最后一次完整输出。
        /// </summary>
        /// <remarks>
        /// 配置未变时复用处理器数组。回调修改配置只影响后续调用，包括同线程嵌套执行。
        /// 输出仅在兼容输入类型时传给下一阶段。不支持与执行并发修改配置。
        /// </remarks>
        public DataflowResult<TOutput> Execute(TInput input, IDataflowContext context)
        {
            if (context == null)
            {
                context = new DataflowContext();
            }

            if (context.IsAborted)
            {
                return DataflowResult<TOutput>.Aborted(default, 0);
            }

            var processors = _processorSnapshot ??= _processors.ToArray();
            if (processors.Length == 0)
            {
                return DataflowResult<TOutput>.Success(default, 0);
            }

            int processedCount = 0;
            int failedProcessorIndex = -1;
#nullable enable annotations
            string? failedProcessorName = null;
#nullable restore annotations
            var lastOutput = default(TOutput);
            try
            {
                for (int i = 0; i < processors.Length; i++)
                {
                    if (context.IsAborted)
                    {
                        return DataflowResult<TOutput>.Aborted(lastOutput, processedCount);
                    }

                    var processor = processors[i];
                    failedProcessorIndex = i;
                    failedProcessorName = null;
                    failedProcessorName = processor.Name;
                    lastOutput = processor.Process(input, context);

                    if (lastOutput is TInput nextInput)
                    {
                        input = nextInput;
                    }

                    processedCount++;

                    if (context.IsAborted)
                    {
                        return DataflowResult<TOutput>.Aborted(lastOutput, processedCount);
                    }
                }

                return DataflowResult<TOutput>.Success(lastOutput, processedCount);
            }
            catch (Exception ex)
            {
                return DataflowResult<TOutput>.Failure(
                    ex,
                    lastOutput,
                    processedCount,
                    failedProcessorIndex,
                    failedProcessorName);
            }
        }

        /// <summary>
        /// 向配置末尾追加非空处理器并返回当前管线；已开始的执行仍使用原快照。
        /// </summary>
        public IDataflowPipeline<TInput, TOutput> AddProcessor(IDataflowProcessor<TInput, TOutput> processor)
        {
            if (processor == null)
            {
                throw new ArgumentNullException(nameof(processor));
            }

            _processors.Add(processor);
            _processorSnapshot = null;
            return this;
        }

        /// <summary>
        /// 先检查批次数组及所有项目再按顺序追加；存在空项时整批不写入。
        /// </summary>
        public IDataflowPipeline<TInput, TOutput> AddProcessors(params IDataflowProcessor<TInput, TOutput>[] processors)
        {
            if (processors == null)
            {
                throw new ArgumentNullException(nameof(processors));
            }

            for (var i = 0; i < processors.Length; i++)
            {
                if (processors[i] == null)
                    throw new ArgumentException("Processor batches cannot contain null entries.", nameof(processors));
            }

            if (processors.Length != 0)
            {
                _processors.AddRange(processors);
                _processorSnapshot = null;
            }
            return this;
        }

        /// <summary>
        /// 在指定索引插入非空处理器；索引允许等于当前数量，表示追加。
        /// </summary>
        public IDataflowPipeline<TInput, TOutput> InsertProcessor(int index, IDataflowProcessor<TInput, TOutput> processor)
        {
            if (processor == null)
            {
                throw new ArgumentNullException(nameof(processor));
            }

            if (index < 0 || index > _processors.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            _processors.Insert(index, processor);
            _processorSnapshot = null;
            return this;
        }

        /// <summary>
        /// 按当前配置索引移除处理器；越界返回假，不影响已开始的执行。
        /// </summary>
        public bool RemoveProcessor(int index)
        {
            if (index < 0 || index >= _processors.Count)
            {
                return false;
            }

            _processors.RemoveAt(index);
            _processorSnapshot = null;
            return true;
        }

        /// <summary>
        /// 清空后续执行的处理器配置；已开始的执行仍使用原快照。
        /// </summary>
        public void Clear()
        {
            _processors.Clear();
            _processorSnapshot = Array.Empty<IDataflowProcessor<TInput, TOutput>>();
        }

        /// <summary>
        /// 按当前配置索引返回处理器实例；越界抛出参数范围异常。
        /// </summary>
        public IDataflowProcessor<TInput, TOutput> GetProcessor(int index)
        {
            if (index < 0 || index >= _processors.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _processors[index];
        }

        /// <summary>
        /// 复制当前配置的顺序和名称，但共享处理器实例，不复制其状态。
        /// </summary>
        public DataflowPipeline<TInput, TOutput> Clone()
        {
            var clone = new DataflowPipeline<TInput, TOutput>(Name);
            foreach (var processor in _processors)
            {
                clone.AddProcessor(processor);
            }
            return clone;
        }
    }

    /// <summary>
    /// 数据流管线构建器
    /// 提供流畅的管线构建接口
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    /// <typeparam name="TOutput">输出类型</typeparam>
    public class DataflowPipelineBuilder<TInput, TOutput>
    {
        private readonly DataflowPipeline<TInput, TOutput> _pipeline;

        /// <summary>
        /// 使用指定名称创建构建器；为空引用时使用管线的默认名称规则。
        /// </summary>
        public DataflowPipelineBuilder(string name = null)
        {
            _pipeline = new DataflowPipeline<TInput, TOutput>(name);
        }

        /// <summary>
        /// 添加处理器
        /// </summary>
        public DataflowPipelineBuilder<TInput, TOutput> Add(IDataflowProcessor<TInput, TOutput> processor)
        {
            _pipeline.AddProcessor(processor);
            return this;
        }

        /// <summary>
        /// 添加处理器类型（使用默认构造）
        /// </summary>
        public DataflowPipelineBuilder<TInput, TOutput> Add<TProcessor>() where TProcessor : IDataflowProcessor<TInput, TOutput>, new()
        {
            _pipeline.AddProcessor(new TProcessor());
            return this;
        }

        /// <summary>
        /// 添加处理动作
        /// </summary>
        public DataflowPipelineBuilder<TInput, TOutput> Add(Func<TInput, IDataflowContext, TOutput> process)
        {
            _pipeline.AddProcessor(new LambdaProcessor(process));
            return this;
        }

        /// <summary>
        /// 插入处理器
        /// </summary>
        public DataflowPipelineBuilder<TInput, TOutput> Insert(int index, IDataflowProcessor<TInput, TOutput> processor)
        {
            _pipeline.InsertProcessor(index, processor);
            return this;
        }

        /// <summary>
        /// 根据当前配置构建独立的管线列表；处理器实例仍与构建器共享。
        /// </summary>
        public DataflowPipeline<TInput, TOutput> Build()
        {
            return _pipeline.Clone();
        }

        /// <summary>
        /// Lambda 处理器
        /// </summary>
        private class LambdaProcessor : IDataflowProcessor<TInput, TOutput>
        {
            private readonly Func<TInput, IDataflowContext, TOutput> _process;

            public string Name => "LambdaProcessor";

            public LambdaProcessor(Func<TInput, IDataflowContext, TOutput> process)
            {
                _process = process ?? throw new ArgumentNullException(nameof(process));
            }

            public TOutput Process(TInput input, IDataflowContext context)
            {
                return _process(input, context);
            }
        }
    }

    /// <summary>
    /// 静态扩展方法
    /// </summary>
    public static class DataflowPipelineExtensions
    {
        /// <summary>
        /// 创建管线构建器
        /// </summary>
        public static DataflowPipelineBuilder<TInput, TOutput> NewPipeline<TInput, TOutput>(string name = null)
        {
            return new DataflowPipelineBuilder<TInput, TOutput>(name);
        }
    }
}

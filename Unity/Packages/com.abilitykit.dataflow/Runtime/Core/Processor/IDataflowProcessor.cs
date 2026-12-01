using System;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 定义单个同步处理阶段的名称、输入、上下文与输出。
    /// </summary>
    /// <typeparam name="TInput">输入数据类型</typeparam>
    /// <typeparam name="TOutput">输出数据类型</typeparam>
    public interface IDataflowProcessor<in TInput, TOutput>
    {
        /// <summary>
        /// 获取在执行诊断中标识本阶段的名称。
        /// </summary>
        string Name { get; }

        /// <summary>
        /// 使用调用方提供的上下文处理一个值，并产生本阶段输出。
        /// </summary>
        /// <param name="input">输入数据</param>
        /// <param name="context">数据流上下文</param>
        /// <returns>处理后的输出数据</returns>
        TOutput Process(TInput input, IDataflowContext context);
    }

    /// <summary>
    /// 按前置、处理、后置顺序调用派生类钩子。
    /// </summary>
    /// <typeparam name="TInput">输入数据类型</typeparam>
    /// <typeparam name="TOutput">输出数据类型</typeparam>
    public abstract class DataflowProcessor<TInput, TOutput> : IDataflowProcessor<TInput, TOutput>
    {
        /// <summary>
        /// 获取诊断名称，默认使用实际类型的名称。
        /// </summary>
        public virtual string Name => GetType().Name;

        /// <summary>
        /// 在非空上下文中执行处理钩子并返回输出；任一钩子抛错即停止并传播异常。
        /// </summary>
        public virtual TOutput Process(TInput input, IDataflowContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            OnBeforeProcess(input, context);
            var result = OnProcess(input, context);
            OnAfterProcess(input, context, result);
            return result;
        }

        /// <summary>
        /// 在计算输出前调用，默认不执行操作。
        /// </summary>
        protected virtual void OnBeforeProcess(TInput input, IDataflowContext context) { }

        /// <summary>
        /// 计算本阶段输出。
        /// </summary>
        protected abstract TOutput OnProcess(TInput input, IDataflowContext context);

        /// <summary>
        /// 仅在计算正常返回后调用，默认不执行操作。
        /// </summary>
        protected virtual void OnAfterProcess(TInput input, IDataflowContext context, TOutput result) { }
    }

    /// <summary>
    /// 提供输入与输出同类型的基本透传阶段。
    /// </summary>
    /// <typeparam name="T">数据类型</typeparam>
    public abstract class DataflowProcessor<T> : DataflowProcessor<T, T>
    {
        /// <summary>
        /// 原样返回输入，派生类可覆盖此行为。
        /// </summary>
        protected override T OnProcess(T input, IDataflowContext context)
        {
            return input;
        }
    }
}

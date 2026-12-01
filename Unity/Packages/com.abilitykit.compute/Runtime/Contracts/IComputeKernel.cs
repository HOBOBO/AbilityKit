#nullable enable

namespace AbilityKit.Compute
{
    /// <summary>
    /// 定义批量计算中单个元素的独立计算规则。
    /// </summary>
    /// <remarks>
    /// 后端可并发执行，且不保证元素执行顺序。实现不得修改内核状态或依赖共享可变状态。
    /// </remarks>
    public interface IComputeKernel<TInput, TOutput>
        where TInput : unmanaged
        where TOutput : unmanaged
    {
        /// <summary>
        /// 根据一个输入值计算对应的输出值。
        /// </summary>
        TOutput Execute(in TInput input);
    }
}

using System;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 选择兼容组合节点终止与汇总策略，不指示实际并发。
    /// </summary>
    public enum ECompositeMode
    {
        /// <summary>
        /// 表示按顺序组合子节点的模式。
        /// </summary>
        Sequence,
        /// <summary>
        /// 表示选择有效分支的模式。
        /// </summary>
        Selector,
        /// <summary>
        /// 同步遍历并汇总多个子节点。
        /// </summary>
        Parallel,
        /// <summary>
        /// 遍历中遇到成功子节点即退出的并列模式。
        /// </summary>
        ParallelSelector,
        /// <summary>
        /// 遍历中遇到失败子节点即退出的并列模式。
        /// </summary>
        ParallelSequence
    }
}

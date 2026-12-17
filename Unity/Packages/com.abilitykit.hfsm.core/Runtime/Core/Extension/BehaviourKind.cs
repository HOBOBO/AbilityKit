#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 指定动作树节点的构建及执行方式。
    /// </summary>
    public enum BehaviourKind
    {
        /// <summary>
        /// 由宿主工厂构造的动作叶子。
        /// </summary>
        Action = 0,
        /// <summary>
        /// 按顺序推进子项，前一项成功后才进入下一项。
        /// </summary>
        Sequence = 1,
        /// <summary>
        /// 按顺序尝试候选，失败时尝试下一项。
        /// </summary>
        Selector = 2,
        /// <summary>
        /// 同次推进中按顺序推进尚在运行的各子项，并汇总其结果。
        /// </summary>
        Parallel = 3,
        /// <summary>
        /// 对单个子项反转成功与失败，保留运行中和取消结果。
        /// </summary>
        Invert = 4,
        /// <summary>
        /// 重复执行单个子项，只有子项成功才计入重复次数。
        /// </summary>
        Repeat = 5,
        /// <summary>
        /// 对单个子项计时；仍在运行且达到时限时中止并判为失败。
        /// </summary>
        Timeout = 6,
        /// <summary>
        /// 由宿主按条件键求值的叶子，返回成功或失败。
        /// </summary>
        Condition = 7,
        /// <summary>
        /// 按指定时间增量等待时长阈值，达到时返回成功。
        /// </summary>
        Delay = 8,
    }
}

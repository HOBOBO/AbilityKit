using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 指定并行节点达到失败阈值需要多少分支失败；取消计入失败数。
    /// </summary>
    public enum ParallelFailurePolicy
    {
        /// <summary>
        /// 任一分支失败即达到失败阈值。
        /// </summary>
        Any = 0,
        /// <summary>
        /// 全部分支失败才达到失败阈值。
        /// </summary>
        All = 1,
    }
}

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 指定并行节点达到成功阈值需要多少分支成功。
    /// </summary>
    public enum ParallelSuccessPolicy
    {
        /// <summary>
        /// 所有分支成功才达到成功阈值。
        /// </summary>
        All = 0,
        /// <summary>
        /// 任一分支成功即达到成功阈值。
        /// </summary>
        Any = 1,
    }
}

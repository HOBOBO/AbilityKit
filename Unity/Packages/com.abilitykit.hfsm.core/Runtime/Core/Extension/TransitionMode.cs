#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 指定触发局部转换所需的动作结果条件。
    /// </summary>
    public enum TransitionMode
    {
        /// <summary>
        /// 不检查来源动作结果，只检查可选条件键。
        /// </summary>
        Condition = 0,
        /// <summary>
        /// 要求来源为已完成且结果为成功的动作状态，并满足可选条件。
        /// </summary>
        OnSucceeded = 1,
        /// <summary>
        /// 要求来源为已完成且结果为失败的动作状态，并满足可选条件。
        /// </summary>
        OnFailed = 2,
        /// <summary>
        /// 要求来源为已完成且结果不是运行中的动作状态，并满足可选条件。
        /// </summary>
        OnFinished = 3,
    }
}

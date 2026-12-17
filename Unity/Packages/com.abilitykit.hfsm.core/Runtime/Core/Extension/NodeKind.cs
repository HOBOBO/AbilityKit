#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 区分分层配置中的叶状态和嵌套机器节点。
    /// </summary>
    public enum NodeKind
    {
        /// <summary>
        /// 由动作行为根节点驱动的状态。
        /// </summary>
        ActionState = 0,
        /// <summary>
        /// 包含子状态和转换的嵌套状态机。
        /// </summary>
        StateMachine = 1,
    }
}

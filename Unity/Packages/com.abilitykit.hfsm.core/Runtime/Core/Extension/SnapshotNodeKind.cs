using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 标识树形快照中的节点是机器结构还是复合动作状态。
    /// </summary>
    public enum SnapshotNodeKind
    {
        /// <summary>
        /// 旧版状态机结构节点，可包含子节点。
        /// </summary>
        StateMachine = 0,
        /// <summary>
        /// 复合动作状态叶子，携带动作行为进度。
        /// </summary>
        CompositeActionState = 1,
    }
}

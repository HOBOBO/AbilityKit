using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 可选的动作中断契约，用于状态或父组合停止时清理节点持有的工作。
    /// 中断后仍应允许调用重置开始新一轮。
    /// </summary>
    public interface IInterruptibleActionBehaviour : IActionBehaviour
    {
        /// <summary>
        /// 用本次上下文中止节点拥有的工作；调用本入口不是一次正常推进。
        /// </summary>
        void Abort(in ActionBehaviourContext ctx);
    }
}

using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 定义由宿主串行重置和推进的动作行为节点。
    /// </summary>
    public interface IActionBehaviour
    {
        /// <summary>
        /// 重置本节点以开始新一轮执行。
        /// </summary>
        void Reset();

        /// <summary>
        /// 用本次上下文同步推进节点，返回是否需要后续推进或本轮终止结果。
        /// </summary>
        ActionBehaviourStatus Tick(in ActionBehaviourContext ctx);
    }
}

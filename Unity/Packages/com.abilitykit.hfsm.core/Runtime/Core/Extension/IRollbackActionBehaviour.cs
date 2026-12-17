using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 定义动作节点的可选进度快照契约；不负责还原外部业务对象或副作用。
    /// </summary>
    public interface IRollbackActionBehaviour : IActionBehaviour
    {
        /// <summary>
        /// 捕获当前节点及其支持回滚的子节点所需的运行进度。
        /// </summary>
        ActionBehaviourSnapshot CaptureSnapshot();

        /// <summary>
        /// 向兼容节点导入快照进度；无效数据的处理和失败后的状态由实现决定。
        /// </summary>
        void RestoreSnapshot(ActionBehaviourSnapshot snapshot);
    }
}

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 在每次推进中同步求值条件，行为本身不积累运行进度。
    /// </summary>
    public sealed class ConditionBehaviour : IRollbackActionBehaviour
    {
        private readonly ActionBehaviourPredicate _predicate;

        /// <summary>
        /// 保存条件委托；缺少委托时节点推进返回失败。
        /// </summary>
        public ConditionBehaviour(ActionBehaviourPredicate predicate)
        {
            _predicate = predicate;
        }

        /// <summary>
        /// 无内部进度需要重置。
        /// </summary>
        public void Reset()
        {
        }

        /// <summary>
        /// 调用条件委托并将真假映射为成功或失败；条件抛出的异常向外传播。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            return _predicate != null && _predicate(in ctx)
                ? ActionBehaviourStatus.Success
                : ActionBehaviourStatus.Failure;
        }

        /// <summary>
        /// 捕获节点种类标记，不保存委托或其外部状态。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(nameof(ConditionBehaviour));
        }

        /// <summary>
        /// 校验快照种类；节点没有其他字段需要恢复。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(ConditionBehaviour));
        }
    }
}

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 包装一个子行为并反转成功和失败，不改变运行中或取消结果。
    /// </summary>
    public sealed class InvertBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly IActionBehaviour _child;

        /// <summary>
        /// 保存子行为引用；空子项推进时判为失败。
        /// </summary>
        public InvertBehaviour(IActionBehaviour child)
        {
            _child = child;
        }

        /// <summary>
        /// 若有子行为则重置它，节点本身不缓存结果。
        /// </summary>
        public void Reset()
        {
            _child?.Reset();
        }

        /// <summary>
        /// 推进子行为并交换成功与失败；缺少子项时返回失败。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            if (_child == null) return ActionBehaviourStatus.Failure;
            var status = _child.Tick(in ctx);
            return status switch
            {
                ActionBehaviourStatus.Success => ActionBehaviourStatus.Failure,
                ActionBehaviourStatus.Failure => ActionBehaviourStatus.Success,
                _ => status,
            };
        }

        /// <summary>
        /// 只在子行为支持中断时转发中断通知。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
            SequenceBehaviour.AbortChild(_child, in ctx);
        }

        /// <summary>
        /// 捕获唯一子行为快照；缺少子项或子项不支持回滚时抛出异常。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(
                nameof(InvertBehaviour),
                children: SequenceBehaviour.CaptureChildren(new[] { _child }, nameof(InvertBehaviour)));
        }

        /// <summary>
        /// 校验节点种类及子项数量，再恢复子行为进度。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(InvertBehaviour));
            SequenceBehaviour.RestoreChildren(new[] { _child }, snapshot.Children, nameof(InvertBehaviour));
        }
    }
}

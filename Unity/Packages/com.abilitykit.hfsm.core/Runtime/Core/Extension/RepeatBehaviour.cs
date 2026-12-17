using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 重复推进子项，每次成功计数；未达到次数时重置子项并等待下次推进。
    /// </summary>
    public sealed class RepeatBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly IActionBehaviour _child;
        private readonly int _count;
        private int _completedCount;

        /// <summary>
        /// 保存子项与重复上限；负数为无限次数，零表示无需执行子项即可完成，但仍需要非空子项。
        /// </summary>
        public RepeatBehaviour(IActionBehaviour child, int count = -1)
        {
            _child = child;
            _count = count;
        }

        /// <summary>
        /// 将成功计数清零并重置非空子项。
        /// </summary>
        public void Reset()
        {
            _completedCount = 0;
            _child?.Reset();
        }

        /// <summary>
        /// 至多推进一次子项；达到次数即成功，其他非成功结果原样转发。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            if (_child == null) return ActionBehaviourStatus.Failure;
            if (_count == 0) return ActionBehaviourStatus.Success;

            var status = _child.Tick(in ctx);
            if (status != ActionBehaviourStatus.Success) return status;

            _completedCount++;
            if (_count > 0 && _completedCount >= _count) return ActionBehaviourStatus.Success;

            _child.Reset();
            return ActionBehaviourStatus.Running;
        }

        /// <summary>
        /// 将中断转发给支持中断的子项，不清空计数。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
            SequenceBehaviour.AbortChild(_child, in ctx);
        }

        /// <summary>
        /// 写入当前成功次数和子项快照；缺少可回滚子项时抛出异常。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(
                nameof(RepeatBehaviour),
                integerValue: _completedCount,
                children: SequenceBehaviour.CaptureChildren(new[] { _child }, nameof(RepeatBehaviour)));
        }

        /// <summary>
        /// 校验种类与成功计数范围，再恢复计数和子项；后续子项失败时计数可能已改变。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(RepeatBehaviour));
            if (snapshot.IntegerValue < 0 || (_count >= 0 && snapshot.IntegerValue > _count))
            {
                throw new InvalidOperationException("Repeat action snapshot has an invalid completed count.");
            }

            _completedCount = snapshot.IntegerValue;
            SequenceBehaviour.RestoreChildren(new[] { _child }, snapshot.Children, nameof(RepeatBehaviour));
        }
    }
}

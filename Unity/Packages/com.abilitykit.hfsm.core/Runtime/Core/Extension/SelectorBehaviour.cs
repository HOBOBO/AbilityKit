using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 按添加顺序尝试候选，失败才前进；运行中、成功或取消都会结束本次尝试循环。
    /// </summary>
    public sealed class SelectorBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly List<IActionBehaviour> _children = new List<IActionBehaviour>();
        private int _index;

        /// <summary>
        /// 将非空子项追加为候选并返回当前节点，不移动当前索引。
        /// </summary>
        public SelectorBehaviour Add(IActionBehaviour child)
        {
            if (child != null) _children.Add(child);
            return this;
        }

        /// <summary>
        /// 从第一个候选重新开始并按添加顺序重置所有子项。
        /// </summary>
        public void Reset()
        {
            _index = 0;
            for (var i = 0; i < _children.Count; i++) _children[i].Reset();
        }

        /// <summary>
        /// 用同一次上下文逐项尝试；全部失败或没有候选时返回失败，取消不会尝试下一项。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            while (_index < _children.Count)
            {
                var status = _children[_index].Tick(in ctx);
                if (status == ActionBehaviourStatus.Running) return ActionBehaviourStatus.Running;
                if (status == ActionBehaviourStatus.Success) return ActionBehaviourStatus.Success;
                if (status == ActionBehaviourStatus.Cancelled) return ActionBehaviourStatus.Cancelled;
                _index++;
            }

            return ActionBehaviourStatus.Failure;
        }

        /// <summary>
        /// 只对当前候选转发中断，且该候选须支持中断。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
            if (_index < _children.Count) SequenceBehaviour.AbortChild(_children[_index], in ctx);
        }

        /// <summary>
        /// 捕获当前候选索引和全部子项快照，不支持回滚的子项会导致失败。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(
                nameof(SelectorBehaviour),
                integerValue: _index,
                children: SequenceBehaviour.CaptureChildren(_children, nameof(SelectorBehaviour)));
        }

        /// <summary>
        /// 先恢复子项再校验并恢复当前索引；失败不会撤销已导入的子项。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(SelectorBehaviour));
            SequenceBehaviour.RestoreChildren(_children, snapshot.Children, nameof(SelectorBehaviour));
            if (snapshot.IntegerValue < 0 || snapshot.IntegerValue > _children.Count)
            {
                throw new InvalidOperationException(
                    $"Selector action index '{snapshot.IntegerValue}' is outside [0, {_children.Count}].");
            }

            _index = snapshot.IntegerValue;
        }
    }
}

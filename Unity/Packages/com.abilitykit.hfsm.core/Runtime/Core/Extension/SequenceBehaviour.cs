using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 顺序执行子项，只有当前项成功才继续，其他结果原样返回。
    /// </summary>
    public sealed class SequenceBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly List<IActionBehaviour> _children = new List<IActionBehaviour>();
        private int _index;

        /// <summary>
        /// 将非空子项追加到序列末尾并返回当前节点，不重置当前索引。
        /// </summary>
        public SequenceBehaviour Add(IActionBehaviour child)
        {
            if (child != null) _children.Add(child);
            return this;
        }

        /// <summary>
        /// 从第一项重新开始并按添加顺序重置全部子项。
        /// </summary>
        public void Reset()
        {
            _index = 0;
            for (var i = 0; i < _children.Count; i++) _children[i].Reset();
        }

        /// <summary>
        /// 继续推进当前项，成功时同次使用原上下文推进下一项；空序列和执行完毕均成功。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            while (_index < _children.Count)
            {
                var status = _children[_index].Tick(in ctx);
                if (status == ActionBehaviourStatus.Running) return ActionBehaviourStatus.Running;
                if (status != ActionBehaviourStatus.Success) return status;
                _index++;
            }

            return ActionBehaviourStatus.Success;
        }

        /// <summary>
        /// 只对当前子项转发中断，且该子项须支持中断。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
            if (_index < _children.Count) AbortChild(_children[_index], in ctx);
        }

        /// <summary>
        /// 捕获序列当前索引和全部子项的快照，不支持回滚的子项会导致失败。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(
                nameof(SequenceBehaviour),
                integerValue: _index,
                children: CaptureChildren(_children, nameof(SequenceBehaviour)));
        }

        /// <summary>
        /// 先恢复子项，再校验并恢复索引；失败不会撤销已导入的子项。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(SequenceBehaviour));
            RestoreChildren(_children, snapshot.Children, nameof(SequenceBehaviour));
            if (snapshot.IntegerValue < 0 || snapshot.IntegerValue > _children.Count)
            {
                throw new InvalidOperationException(
                    $"Sequence action index '{snapshot.IntegerValue}' is outside [0, {_children.Count}].");
            }

            _index = snapshot.IntegerValue;
        }

        internal static ActionBehaviourSnapshot[] CaptureChildren(
            IReadOnlyList<IActionBehaviour> children,
            string ownerKind)
        {
            var snapshots = new ActionBehaviourSnapshot[children.Count];
            for (var i = 0; i < children.Count; i++)
            {
                if (!(children[i] is IRollbackActionBehaviour rollbackBehaviour))
                {
                    throw new InvalidOperationException(
                        $"Action '{children[i]?.GetType().FullName ?? "null"}' in '{ownerKind}' does not support rollback.");
                }

                snapshots[i] = rollbackBehaviour.CaptureSnapshot();
            }

            return snapshots;
        }

        internal static void RestoreChildren(
            IReadOnlyList<IActionBehaviour> children,
            IReadOnlyList<ActionBehaviourSnapshot> snapshots,
            string ownerKind)
        {
            if (snapshots == null || snapshots.Count != children.Count)
            {
                throw new InvalidOperationException(
                    $"Action snapshot for '{ownerKind}' has {snapshots?.Count ?? 0} children; expected {children.Count}.");
            }

            for (var i = 0; i < children.Count; i++)
            {
                if (!(children[i] is IRollbackActionBehaviour rollbackBehaviour))
                {
                    throw new InvalidOperationException(
                        $"Action '{children[i]?.GetType().FullName ?? "null"}' in '{ownerKind}' does not support rollback.");
                }

                rollbackBehaviour.RestoreSnapshot(snapshots[i]);
            }
        }

        internal static void AbortChild(IActionBehaviour child, in ActionBehaviourContext ctx)
        {
            if (child is IInterruptibleActionBehaviour interruptible) interruptible.Abort(in ctx);
        }
    }
}

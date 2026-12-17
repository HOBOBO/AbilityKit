using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 在两次重置之间至多执行一次同步回调，之后推进直接返回成功。
    /// </summary>
    public sealed class CallbackBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly Action _action;
        private bool _done;

        /// <summary>
        /// 保存可选的回调，不在构造时调用。
        /// </summary>
        public CallbackBehaviour(Action action)
        {
            _action = action;
        }

        /// <summary>
        /// 清除已执行标记，使下一次推进可以再次调用回调。
        /// </summary>
        public void Reset()
        {
            _done = false;
        }

        /// <summary>
        /// 先标记已执行再同步调用回调；回调异常向外传播，未重置前不会重试。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            if (_done) return ActionBehaviourStatus.Success;
            _done = true;
            _action?.Invoke();
            return ActionBehaviourStatus.Success;
        }

        /// <summary>
        /// 标记本轮已结束而不调用回调；之后推进返回成功，直至重置。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
            _done = true;
        }

        /// <summary>
        /// 捕获已执行标记，不保存委托或外部副作用。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(nameof(CallbackBehaviour), booleanValue: _done);
        }

        /// <summary>
        /// 校验种类后恢复已执行标记，不触发回调。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            ValidateSnapshot(snapshot, nameof(CallbackBehaviour));
            _done = snapshot.BooleanValue;
        }

        internal static void ValidateSnapshot(ActionBehaviourSnapshot snapshot, string expectedKind)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (!string.Equals(snapshot.Kind, expectedKind, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Action snapshot kind '{snapshot.Kind}' cannot restore '{expectedKind}'.");
            }
        }
    }
}

using System;

namespace AbilityKit.Ability.Flow
{
    /// <summary>
    /// 记录一次流程完成信号，可附带唤醒句柄；不提供跨线程同步。
    /// </summary>
    public sealed class FlowCompletion
    {
        private bool _done;
        private bool _succeeded;
        private FlowWakeUp _wakeUp;

        /// <summary>
        /// 指示本轮是否已提交完成信号。
        /// </summary>
        public bool IsDone => _done;
        /// <summary>
        /// 返回本轮是否成功；只有已完成时才应使用此结果。
        /// </summary>
        public bool Succeeded => _succeeded;

        /// <summary>
        /// 替换后续完成时使用的唤醒句柄；不会补发已完成的唤醒。
        /// </summary>
        public void AttachWakeUp(FlowWakeUp wakeUp)
        {
            _wakeUp = wakeUp;
        }

        /// <summary>
        /// 解除当前唤醒绑定，不改变完成状态或结果。
        /// </summary>
        public void DetachWakeUp()
        {
            _wakeUp = null;
        }

        /// <summary>
        /// 首次调用保存成功或失败并请求唤醒；重置前的后续调用无操作。
        /// </summary>
        public void Complete(bool succeeded)
        {
            if (_done) return;
            _done = true;
            _succeeded = succeeded;
            _wakeUp?.Wake();
        }

        /// <summary>
        /// 清空完成状态和结果以供下一轮使用，保留现有唤醒绑定。
        /// </summary>
        public void Reset()
        {
            _done = false;
            _succeeded = false;
        }
    }
}

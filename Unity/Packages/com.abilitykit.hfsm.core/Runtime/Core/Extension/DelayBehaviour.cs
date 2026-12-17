using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 累计所选时间增量直至达到阈值的延迟节点，不启动外部计时器。
    /// </summary>
    public sealed class DelayBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly long _durationRaw;
        private readonly bool _useUnscaled;
        /*
         * 运行时以 Q32.32 原始值累加；兼容快照使用单精度秒数，不保留全部定点精度。
         */
        private long _elapsedRaw;

        /// <summary>
        /// 将以秒计的时长转换为定点阈值，负值归零；可选用非缩放时间增量。
        /// </summary>
        public DelayBehaviour(float duration, bool useUnscaled = false)
        {
            _durationRaw = AbilityKit.Core.Mathematics.DeterministicMathBridge.ToFixed(Math.Max(0f, duration)).RawValue;
            _useUnscaled = useUnscaled;
        }

        /// <summary>
        /// 清除本轮已累计的时长。
        /// </summary>
        public void Reset()
        {
            _elapsedRaw = 0L;
        }

        /// <summary>
        /// 累计本次增量，达到或超过阈值返回成功，否则继续运行。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            _elapsedRaw += AbilityKit.Core.Mathematics.DeterministicMathBridge.ToFixed(ctx.GetScaledDelta(_useUnscaled)).RawValue;
            return _elapsedRaw >= _durationRaw ? ActionBehaviourStatus.Success : ActionBehaviourStatus.Running;
        }

        /// <summary>
        /// 无外部工作需要取消；中断不清除累计时长。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
        }

        /// <summary>
        /// 将当前定点累计时长转换为单精度秒数写入快照。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(
                nameof(DelayBehaviour),
                floatValue: AbilityKit.Deterministic.Fixed64.FromRaw(_elapsedRaw).ToSingle());
        }

        /// <summary>
        /// 校验节点种类，并将快照中的单精度秒数转换回定点累计时长。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(DelayBehaviour));
            _elapsedRaw = AbilityKit.Core.Mathematics.DeterministicMathBridge.ToFixed(snapshot.FloatValue).RawValue;
        }
    }
}

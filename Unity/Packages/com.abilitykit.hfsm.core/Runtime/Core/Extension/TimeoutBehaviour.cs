using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 为单个子项设置运行时限，先评价子项终止结果，再判断仍在运行的子项是否超时。
    /// </summary>
    public sealed class TimeoutBehaviour : IRollbackActionBehaviour, IInterruptibleActionBehaviour
    {
        private readonly IActionBehaviour _child;
        private readonly long _durationRaw;
        private readonly bool _useUnscaled;
        /*
         * 运行中以 Q32.32 原始值累计；快照将累计值转换为单精度秒数，可能损失定点精度。
         */
        private long _elapsedRaw;

        /// <summary>
        /// 保存子项和以秒计的时限，负值归零；可选用非缩放时间增量。
        /// </summary>
        public TimeoutBehaviour(IActionBehaviour child, float duration, bool useUnscaled = false)
        {
            _child = child;
            _durationRaw = AbilityKit.Core.Mathematics.DeterministicMathBridge.ToFixed(Math.Max(0f, duration)).RawValue;
            _useUnscaled = useUnscaled;
        }

        /// <summary>
        /// 清零累计时间并重置非空子项。
        /// </summary>
        public void Reset()
        {
            _elapsedRaw = 0L;
            _child?.Reset();
        }

        /// <summary>
        /// 先推进子项；仅在子项仍运行时累计增量，到达时限则尝试中断并返回失败。
        /// </summary>
        public ActionBehaviourStatus Tick(in ActionBehaviourContext ctx)
        {
            if (_child == null) return ActionBehaviourStatus.Failure;
            var status = _child.Tick(in ctx);
            if (status != ActionBehaviourStatus.Running) return status;

            _elapsedRaw += AbilityKit.Core.Mathematics.DeterministicMathBridge.ToFixed(ctx.GetScaledDelta(_useUnscaled)).RawValue;
            if (_elapsedRaw < _durationRaw) return ActionBehaviourStatus.Running;

            SequenceBehaviour.AbortChild(_child, in ctx);
            return ActionBehaviourStatus.Failure;
        }

        /// <summary>
        /// 将外部中断转发给支持中断的子项，不重置计时。
        /// </summary>
        public void Abort(in ActionBehaviourContext ctx)
        {
            SequenceBehaviour.AbortChild(_child, in ctx);
        }

        /// <summary>
        /// 捕获兼容的单精度累计秒数和子项快照；子项不支持回滚时抛出异常。
        /// </summary>
        public ActionBehaviourSnapshot CaptureSnapshot()
        {
            return new ActionBehaviourSnapshot(
                nameof(TimeoutBehaviour),
                floatValue: AbilityKit.Deterministic.Fixed64.FromRaw(_elapsedRaw).ToSingle(),
                children: SequenceBehaviour.CaptureChildren(new[] { _child }, nameof(TimeoutBehaviour)));
        }

        /// <summary>
        /// 校验种类后恢复累计时间及子项；后续子项失败时计时值可能已改变。
        /// </summary>
        public void RestoreSnapshot(ActionBehaviourSnapshot snapshot)
        {
            CallbackBehaviour.ValidateSnapshot(snapshot, nameof(TimeoutBehaviour));
            _elapsedRaw = AbilityKit.Core.Mathematics.DeterministicMathBridge.ToFixed(snapshot.FloatValue).RawValue;
            SequenceBehaviour.RestoreChildren(new[] { _child }, snapshot.Children, nameof(TimeoutBehaviour));
        }
    }
}

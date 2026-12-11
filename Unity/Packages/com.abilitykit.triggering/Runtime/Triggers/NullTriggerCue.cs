namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 无操作的 TriggerCue 实现（单例）
    /// 当 TriggerPlan 未关联 Cue 时使用此实例
    /// </summary>
    public sealed class NullTriggerCue : ITriggerCue
    {
        /// <summary>
        /// 共享的无操作实现，不为每次派发分配新的回调对象。
        /// </summary>
        public static readonly NullTriggerCue Instance = new NullTriggerCue();

        private NullTriggerCue() { }

        /// <summary>
        /// 忽略条件通过通知，不播放表现或记录诊断。
        /// </summary>
        public void OnConditionPassed(in TriggerCueContext context) { }
        /// <summary>
        /// 忽略条件失败通知，不修改规则状态。
        /// </summary>
        public void OnConditionFailed(in TriggerCueContext context) { }
        /// <summary>
        /// 忽略动作开始前的表现通知。
        /// </summary>
        public void OnBeforeAction(in TriggerCueContext context, int actionIndex) { }
        /// <summary>
        /// 忽略动作完成后的表现通知。
        /// </summary>
        public void OnExecuted(in TriggerCueContext context) { }
        /// <summary>
        /// 忽略中断表现通知，不解除已有中断。
        /// </summary>
        public void OnInterrupted(in TriggerCueContext context) { }
        /// <summary>
        /// 忽略跳过表现通知，不尝试执行备选分支。
        /// </summary>
        public void OnSkipped(in TriggerCueContext context) { }
    }
}

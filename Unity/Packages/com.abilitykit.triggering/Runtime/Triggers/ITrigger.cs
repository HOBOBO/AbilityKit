namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 运行器调用的类型化触发器契约，将条件判断与动作执行分开。
    /// </summary>
    public interface ITrigger<TArgs, TCtx>
    {
        /// <summary>
        /// 针对当前载荷和上下文评估条件，返回是否允许进入动作。
        /// </summary>
        bool Evaluate(in TArgs args, in ExecCtx<TCtx> ctx);
        /// <summary>
        /// 在调用方判定可执行后运行触发器动作，不再由接口层重复求值。
        /// </summary>
        void Execute(in TArgs args, in ExecCtx<TCtx> ctx);

        /// <summary>
        /// 触发器的 Cue 回调处理器。
        /// 默认返回 NullTriggerCue.Instance。
        /// </summary>
        ITriggerCue Cue => NullTriggerCue.Instance;
    }

    /// <summary>
    /// 携带 TriggerId 的触发器接口（用于 Cue 溯源）
    /// </summary>
    public interface ITriggerWithId
    {
        /// <summary>
        /// 标识来源计划或规则，用于诊断与传播来源说明。
        /// </summary>
        int TriggerId { get; }
    }
}

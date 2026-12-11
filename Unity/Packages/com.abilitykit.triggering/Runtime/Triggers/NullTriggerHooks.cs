namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 空生命周期实现（不执行任何操作）
    /// </summary>
    public sealed class NullTriggerLifecycle<TCtx> : ITriggerLifecycle<TCtx>
    {
        /// <summary>
        /// 共享的无操作实现，不为每次派发分配新的回调对象。
        /// </summary>
        public static readonly NullTriggerLifecycle<TCtx> Instance = new NullTriggerLifecycle<TCtx>();

        private NullTriggerLifecycle() { }

        /// <summary>
        /// 忽略触发器注册通知，不保存引用。
        /// </summary>
        public void OnRegistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase, int priority, long order) { }
        /// <summary>
        /// 忽略注销通知，不维护订阅状态。
        /// </summary>
        public void OnUnregistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger) { }
        /// <summary>
        /// 忽略事件派发开始通知。
        /// </summary>
        public void OnEventDispatching<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args) { }
        /// <summary>
        /// 忽略事件派发完成及计数通知。
        /// </summary>
        public void OnEventDispatched<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int executedCount, int shortCircuitedCount) { }
        /// <summary>
        /// 不观察即将发生的条件求值。
        /// </summary>
        public void OnBeforeEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order) { }
        /// <summary>
        /// 忽略条件求值完成通知。
        /// </summary>
        public void OnAfterEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool result) { }
        /// <summary>
        /// 不为即将执行的触发器建立诊断状态。
        /// </summary>
        public void OnBeforeExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order) { }
        /// <summary>
        /// 忽略触发器执行完成通知。
        /// </summary>
        public void OnAfterExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order) { }
        /// <summary>
        /// 忽略短路原因，不修改运行器的传播控制。
        /// </summary>
        public void OnShortCircuit<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, ShortCircuitReason reason) { }
        /// <summary>
        /// 忽略作用域切换，不保存作用域状态。
        /// </summary>
        public void OnScopeTransition(string fromScope, string toScope) { }
        /// <summary>
        /// 忽略条件通过通知，不播放表现或记录诊断。
        /// </summary>
        public void OnConditionPassed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName) { }
        /// <summary>
        /// 忽略条件失败通知，不修改规则状态。
        /// </summary>
        public void OnConditionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName) { }
        /// <summary>
        /// 不跟踪动作进入执行的通知。
        /// </summary>
        public void OnActionExecuting<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions) { }
        /// <summary>
        /// 不记录动作完成结果。
        /// </summary>
        public void OnActionExecuted<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, bool wasInterrupted) { }
        /// <summary>
        /// 不记录动作失败，不接管异常处理。
        /// </summary>
        public void OnActionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, string errorMessage) { }
    }

    /// <summary>
    /// 空观察者实现（不执行任何操作）
    /// </summary>
    public sealed class NullTriggerObserver<TCtx> : ITriggerObserver<TCtx>
    {
        /// <summary>
        /// 共享的无操作实现，不为每次派发分配新的回调对象。
        /// </summary>
        public static readonly NullTriggerObserver<TCtx> Instance = new NullTriggerObserver<TCtx>();

        private NullTriggerObserver() { }

        /// <summary>
        /// 忽略求值观察通知，不改变条件结果。
        /// </summary>
        public void OnEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool passed, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 忽略执行观察通知，不调用动作。
        /// </summary>
        public void OnExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 忽略短路原因，不修改运行器的传播控制。
        /// </summary>
        public void OnShortCircuit<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, AbilityKit.Triggering.Runtime.ETriggerShortCircuitReason reason, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 忽略条件通过通知，不播放表现或记录诊断。
        /// </summary>
        public void OnConditionPassed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 忽略条件失败通知，不修改规则状态。
        /// </summary>
        public void OnConditionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 不跟踪动作进入执行的通知。
        /// </summary>
        public void OnActionExecuting<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 不记录动作完成结果。
        /// </summary>
        public void OnActionExecuted<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, bool wasInterrupted, in ExecCtx<TCtx> ctx) { }
        /// <summary>
        /// 不记录动作失败，不接管异常处理。
        /// </summary>
        public void OnActionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, string errorMessage, in ExecCtx<TCtx> ctx) { }
    }

    /// <summary>
    /// 空追踪器实现（不执行任何操作）
    /// </summary>
    public sealed class NullTriggerTracer<TCtx> : ITriggerTracer<TCtx>
    {
        /// <summary>
        /// 共享的无操作实现，不为每次派发分配新的回调对象。
        /// </summary>
        public static readonly NullTriggerTracer<TCtx> Instance = new NullTriggerTracer<TCtx>();

        private NullTriggerTracer() { }

        /// <summary>
        /// 返回默认追踪范围，不分配追踪状态。
        /// </summary>
        public TraceScope BeginTrace<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args) => default;
        /// <summary>
        /// 忽略触发器记录，不持有记录数据。
        /// </summary>
        public void RecordTrigger<TArgs>(TraceScope scope, TriggerTraceRecord record) { }
        /// <summary>
        /// 忽略结束通知；无追踪资源需要释放。
        /// </summary>
        public void EndTrace(TraceScope scope) { }
    }
}

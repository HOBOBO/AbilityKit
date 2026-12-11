using AbilityKit.Core.Logging;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 调试用生命周期实现
    /// 输出详细的触发器执行日志
    /// </summary>
    public sealed class DebugTriggerLifecycle<TCtx> : ITriggerLifecycle<TCtx>
    {
        private readonly string _scopeName;
        private readonly bool _logEvaluate;
        private readonly bool _logExecute;
        private readonly bool _logShortCircuit;

        /// <summary>
        /// 配置触发器调试日志的输出行为。
        /// </summary>
        public DebugTriggerLifecycle(string scopeName = null, bool logEvaluate = true, bool logExecute = true, bool logShortCircuit = true)
        {
            _scopeName = scopeName ?? "Trigger";
            _logEvaluate = logEvaluate;
            _logExecute = logExecute;
            _logShortCircuit = logShortCircuit;
        }

        /// <summary>
        /// 记录触发器的注册身份及排序信息。
        /// </summary>
        public void OnRegistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase, int priority, long order)
        {
            Log.Info($"[{_scopeName}] Registered: {key.StringId ?? key.IntId.ToString()} Phase={phase} Priority={priority}");
        }

        /// <summary>
        /// 报告已撤销的触发器注册。
        /// </summary>
        public void OnUnregistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger)
        {
            Log.Info($"[{_scopeName}] Unregistered: {key.StringId ?? key.IntId.ToString()}");
        }

        /// <summary>
        /// 记录事件开始派发的诊断信息。
        /// </summary>
        public void OnEventDispatching<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args)
        {
            Log.Info($"[{_scopeName}] >>> Dispatching: {key.StringId ?? key.IntId.ToString()}");
        }

        /// <summary>
        /// 记录事件派发完成及执行、短路计数。
        /// </summary>
        public void OnEventDispatched<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int executedCount, int shortCircuitedCount)
        {
            Log.Info($"[{_scopeName}] <<< Dispatched: {key.StringId ?? key.IntId.ToString()} Executed={executedCount} ShortCircuited={shortCircuitedCount}");
        }

        /// <summary>
        /// 报告即将评估的触发器及排序信息。
        /// </summary>
        public void OnBeforeEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            if (_logEvaluate)
                Log.Info($"[{_scopeName}] Evaluate [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()}");
        }

        /// <summary>
        /// 报告触发器评估的布尔结果。
        /// </summary>
        public void OnAfterEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool result)
        {
            if (_logEvaluate)
                Log.Info($"[{_scopeName}] Evaluate [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()} = {result}");
        }

        /// <summary>
        /// 报告动作入口即将开始执行。
        /// </summary>
        public void OnBeforeExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            if (_logExecute)
                Log.Info($"[{_scopeName}] Execute [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()}");
        }

        /// <summary>
        /// 报告触发器执行返回。
        /// </summary>
        public void OnAfterExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            if (_logExecute)
                Log.Info($"[{_scopeName}] Executed [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()}");
        }

        /// <summary>
        /// 记录派发短路及原因，不修改传播控制。
        /// </summary>
        public void OnShortCircuit<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, ShortCircuitReason reason)
        {
            if (_logShortCircuit)
                Log.Warning($"[{_scopeName}] ShortCircuit [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()} Reason={reason}");
        }

        /// <summary>
        /// 记录触发作用域切换。
        /// </summary>
        public void OnScopeTransition(string fromScope, string toScope)
        {
            Log.Info($"[{_scopeName}] Scope: {fromScope} -> {toScope}");
        }

        /// <summary>
        /// 输出条件通过的诊断信息。
        /// </summary>
        public void OnConditionPassed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName)
        {
            if (_logEvaluate)
                Log.Info($"[{_scopeName}] Condition Passed [{phase},{priority},{order}] {conditionName}(Id={conditionId})");
        }

        /// <summary>
        /// 输出条件不通过的诊断信息。
        /// </summary>
        public void OnConditionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName)
        {
            if (_logEvaluate)
                Log.Warning($"[{_scopeName}] Condition Failed [{phase},{priority},{order}] {conditionName}(Id={conditionId})");
        }

        /// <summary>
        /// 报告即将运行的动作及其位置。
        /// </summary>
        public void OnActionExecuting<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions)
        {
            if (_logExecute)
                Log.Info($"[{_scopeName}] Action [{phase},{priority},{order}] [{actionIndex}/{totalActions}] {actionName}(Id={actionId})");
        }

        /// <summary>
        /// 报告动作完成及中断信息。
        /// </summary>
        public void OnActionExecuted<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, bool wasInterrupted)
        {
            if (_logExecute)
                {
                    if (wasInterrupted)
                        Log.Warning($"[{_scopeName}] Action Interrupted [{actionIndex}/{totalActions}] {actionName}(Id={actionId})");
                    else
                        Log.Info($"[{_scopeName}] Action Done [{actionIndex}/{totalActions}] {actionName}(Id={actionId})");
                }
        }

        /// <summary>
        /// 记录动作失败的诊断信息，不重试动作。
        /// </summary>
        public void OnActionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, string errorMessage)
        {
            Log.Error($"[{_scopeName}] Action Error [{actionIndex}/{totalActions}] {actionName}(Id={actionId}): {errorMessage}");
        }
    }
}

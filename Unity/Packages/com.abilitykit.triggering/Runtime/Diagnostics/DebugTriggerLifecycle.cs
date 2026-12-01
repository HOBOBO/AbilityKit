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

        public DebugTriggerLifecycle(string scopeName = null, bool logEvaluate = true, bool logExecute = true, bool logShortCircuit = true)
        {
            _scopeName = scopeName ?? "Trigger";
            _logEvaluate = logEvaluate;
            _logExecute = logExecute;
            _logShortCircuit = logShortCircuit;
        }

        public void OnRegistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase, int priority, long order)
        {
            Log.Info($"[{_scopeName}] Registered: {key.StringId ?? key.IntId.ToString()} Phase={phase} Priority={priority}");
        }

        public void OnUnregistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger)
        {
            Log.Info($"[{_scopeName}] Unregistered: {key.StringId ?? key.IntId.ToString()}");
        }

        public void OnEventDispatching<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args)
        {
            Log.Info($"[{_scopeName}] >>> Dispatching: {key.StringId ?? key.IntId.ToString()}");
        }

        public void OnEventDispatched<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int executedCount, int shortCircuitedCount)
        {
            Log.Info($"[{_scopeName}] <<< Dispatched: {key.StringId ?? key.IntId.ToString()} Executed={executedCount} ShortCircuited={shortCircuitedCount}");
        }

        public void OnBeforeEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            if (_logEvaluate)
                Log.Info($"[{_scopeName}] Evaluate [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()}");
        }

        public void OnAfterEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool result)
        {
            if (_logEvaluate)
                Log.Info($"[{_scopeName}] Evaluate [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()} = {result}");
        }

        public void OnBeforeExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            if (_logExecute)
                Log.Info($"[{_scopeName}] Execute [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()}");
        }

        public void OnAfterExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            if (_logExecute)
                Log.Info($"[{_scopeName}] Executed [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()}");
        }

        public void OnShortCircuit<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, ShortCircuitReason reason)
        {
            if (_logShortCircuit)
                Log.Warning($"[{_scopeName}] ShortCircuit [{phase},{priority},{order}]: {key.StringId ?? key.IntId.ToString()} Reason={reason}");
        }

        public void OnScopeTransition(string fromScope, string toScope)
        {
            Log.Info($"[{_scopeName}] Scope: {fromScope} -> {toScope}");
        }

        public void OnConditionPassed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName)
        {
            if (_logEvaluate)
                Log.Info($"[{_scopeName}] Condition Passed [{phase},{priority},{order}] {conditionName}(Id={conditionId})");
        }

        public void OnConditionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName)
        {
            if (_logEvaluate)
                Log.Warning($"[{_scopeName}] Condition Failed [{phase},{priority},{order}] {conditionName}(Id={conditionId})");
        }

        public void OnActionExecuting<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions)
        {
            if (_logExecute)
                Log.Info($"[{_scopeName}] Action [{phase},{priority},{order}] [{actionIndex}/{totalActions}] {actionName}(Id={actionId})");
        }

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

        public void OnActionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, string errorMessage)
        {
            Log.Error($"[{_scopeName}] Action Error [{actionIndex}/{totalActions}] {actionName}(Id={actionId}): {errorMessage}");
        }
    }
}

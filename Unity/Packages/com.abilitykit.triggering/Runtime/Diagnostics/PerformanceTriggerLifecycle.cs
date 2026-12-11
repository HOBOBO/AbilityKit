using System.Collections.Generic;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Timing;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 性能监控生命周期实现
    /// </summary>
    public sealed class PerformanceTriggerLifecycle<TCtx> : ITriggerLifecycle<TCtx>
    {
        private readonly Dictionary<int, TriggerStatistics> _statsByTriggerId = new Dictionary<int, TriggerStatistics>();
        private readonly Dictionary<string, TriggerStatistics> _statsByEventName = new Dictionary<string, TriggerStatistics>();
        private readonly Dictionary<string, TriggerStatistics> _statsByScope = new Dictionary<string, TriggerStatistics>();

        private int _currentTriggerId = -1;
        private long _currentEvaluateStart;
        private long _currentExecuteStart;

        /// <summary>
        /// 按触发器维度查看累计统计；求值和执行路径目前以注册序号作为键。
        /// </summary>
        public IReadOnlyDictionary<int, TriggerStatistics> StatsByTriggerId => _statsByTriggerId;
        /// <summary>
        /// 按事件名称查看累计派发、评估、执行及短路数据。
        /// </summary>
        public IReadOnlyDictionary<string, TriggerStatistics> StatsByEventName => _statsByEventName;
        /// <summary>
        /// 按作用域键查看累计统计；当前累加路径使用默认作用域键。
        /// </summary>
        public IReadOnlyDictionary<string, TriggerStatistics> StatsByScope => _statsByScope;

        /// <summary>
        /// 清除已收集的累计统计。
        /// </summary>
        public void Reset()
        {
            _statsByTriggerId.Clear();
            _statsByEventName.Clear();
            _statsByScope.Clear();
        }

        private void IncrementTriggered(string eventName)
        {
            if (!_statsByEventName.TryGetValue(eventName, out var stats))
            {
                stats = new TriggerStatistics();
            }

            stats.TotalTriggered++;
            _statsByEventName[eventName] = stats;
        }

        private void IncrementEvaluated(int triggerId, string eventName, long elapsedTicks)
        {
            if (!_statsByTriggerId.TryGetValue(triggerId, out var byId))
            {
                byId = new TriggerStatistics { TotalEvaluated = 1, TotalEvaluateTicks = elapsedTicks };
                _statsByTriggerId[triggerId] = byId;
            }
            else
            {
                byId.TotalEvaluated++;
                byId.TotalEvaluateTicks += elapsedTicks;
                _statsByTriggerId[triggerId] = byId;
            }

            if (!_statsByEventName.TryGetValue(eventName, out var byEvent))
            {
                byEvent = new TriggerStatistics { TotalEvaluated = 1, TotalEvaluateTicks = elapsedTicks };
                _statsByEventName[eventName] = byEvent;
            }
            else
            {
                byEvent.TotalEvaluated++;
                byEvent.TotalEvaluateTicks += elapsedTicks;
                _statsByEventName[eventName] = byEvent;
            }

            if (!_statsByScope.TryGetValue("Default", out var byScope))
            {
                byScope = new TriggerStatistics { TotalEvaluated = 1, TotalEvaluateTicks = elapsedTicks };
                _statsByScope["Default"] = byScope;
            }
            else
            {
                byScope.TotalEvaluated++;
                byScope.TotalEvaluateTicks += elapsedTicks;
                _statsByScope["Default"] = byScope;
            }
        }

        private void IncrementExecuted(int triggerId, string eventName, long elapsedTicks)
        {
            if (!_statsByTriggerId.TryGetValue(triggerId, out var byId))
            {
                byId = new TriggerStatistics { TotalExecuted = 1, TotalExecuteTicks = elapsedTicks };
                _statsByTriggerId[triggerId] = byId;
            }
            else
            {
                byId.TotalExecuted++;
                byId.TotalExecuteTicks += elapsedTicks;
                _statsByTriggerId[triggerId] = byId;
            }

            if (!_statsByEventName.TryGetValue(eventName, out var byEvent))
            {
                byEvent = new TriggerStatistics { TotalExecuted = 1, TotalExecuteTicks = elapsedTicks };
                _statsByEventName[eventName] = byEvent;
            }
            else
            {
                byEvent.TotalExecuted++;
                byEvent.TotalExecuteTicks += elapsedTicks;
                _statsByEventName[eventName] = byEvent;
            }

            if (!_statsByScope.TryGetValue("Default", out var byScope))
            {
                byScope = new TriggerStatistics { TotalExecuted = 1, TotalExecuteTicks = elapsedTicks };
                _statsByScope["Default"] = byScope;
            }
            else
            {
                byScope.TotalExecuted++;
                byScope.TotalExecuteTicks += elapsedTicks;
                _statsByScope["Default"] = byScope;
            }
        }

        private void IncrementShortCircuited(int triggerId, string eventName)
        {
            if (!_statsByTriggerId.TryGetValue(triggerId, out var byId))
            {
                byId = new TriggerStatistics { TotalShortCircuited = 1 };
                _statsByTriggerId[triggerId] = byId;
            }
            else
            {
                byId.TotalShortCircuited++;
                _statsByTriggerId[triggerId] = byId;
            }

            if (!_statsByEventName.TryGetValue(eventName, out var byEvent))
            {
                byEvent = new TriggerStatistics { TotalShortCircuited = 1 };
                _statsByEventName[eventName] = byEvent;
            }
            else
            {
                byEvent.TotalShortCircuited++;
                _statsByEventName[eventName] = byEvent;
            }

            if (!_statsByScope.TryGetValue("Default", out var byScope))
            {
                byScope = new TriggerStatistics { TotalShortCircuited = 1 };
                _statsByScope["Default"] = byScope;
            }
            else
            {
                byScope.TotalShortCircuited++;
                _statsByScope["Default"] = byScope;
            }
        }

        /// <summary>
        /// 不统计注册次数，也不保存新触发器的引用。
        /// </summary>
        public void OnRegistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase, int priority, long order)
        {
            /*
             * 可以在这里记录触发器注册信息
             */
        }

        /// <summary>
        /// 注销通知不清除累计性能数据。
        /// </summary>
        public void OnUnregistered<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger)
        {
            /*
             * 可以在这里清理统计信息
             */
        }

        /// <summary>
        /// 按事件名称累计一次派发，不计入单条执行的时长。
        /// </summary>
        public void OnEventDispatching<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args)
        {
            var eventName = key.StringId ?? key.IntId.ToString();
            IncrementTriggered(eventName);
        }

        /// <summary>
        /// 派发完成通知不重复更新已分项记录的计数。
        /// </summary>
        public void OnEventDispatched<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int executedCount, int shortCircuitedCount)
        {
            /*
             * 事件派发完成
             */
        }

        /// <summary>
        /// 记录本次评估的单调时钟起点。
        /// </summary>
        public void OnBeforeEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            _currentTriggerId = (int)order;
            _currentEvaluateStart = MonotonicTime.GetTimestamp();
        }

        /// <summary>
        /// 以时钟差累计评估耗时及次数，不按条件成败拆分。
        /// </summary>
        public void OnAfterEvaluate<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool result)
        {
            var elapsed = MonotonicTime.GetTimestamp() - _currentEvaluateStart;
            var eventName = key.StringId ?? key.IntId.ToString();
            IncrementEvaluated((int)order, eventName, elapsed);
        }

        /// <summary>
        /// 保存当前执行开始的单调时钟读数。
        /// </summary>
        public void OnBeforeExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            _currentExecuteStart = MonotonicTime.GetTimestamp();
        }

        /// <summary>
        /// 以时钟差累计该触发器的执行耗时及次数。
        /// </summary>
        public void OnAfterExecute<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order)
        {
            var elapsed = MonotonicTime.GetTimestamp() - _currentExecuteStart;
            var eventName = key.StringId ?? key.IntId.ToString();
            IncrementExecuted((int)order, eventName, elapsed);
        }

        /// <summary>
        /// 累加当前注册顺序和事件对应的短路次数。
        /// </summary>
        public void OnShortCircuit<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, ShortCircuitReason reason)
        {
            var eventName = key.StringId ?? key.IntId.ToString();
            IncrementShortCircuited((int)order, eventName);
        }

        /// <summary>
        /// 当前统计实现不按切换通知修改作用域归类。
        /// </summary>
        public void OnScopeTransition(string fromScope, string toScope)
        {
            /*
             * 可以在这里记录层级切换
             */
        }

        /// <summary>
        /// 单条条件通过不会另行产生性能计数。
        /// </summary>
        public void OnConditionPassed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName)
        {
            /*
             * 可扩展：按 conditionId 统计
             */
        }

        /// <summary>
        /// 单条条件失败不会另行产生性能计数。
        /// </summary>
        public void OnConditionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName)
        {
            /*
             * 可扩展：按 conditionId 统计
             */
        }

        /// <summary>
        /// 本实现仅测触发器整体，不启动单动作计时。
        /// </summary>
        public void OnActionExecuting<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions)
        {
            /*
             * 可扩展：记录每个 Action 执行耗时
             */
        }

        /// <summary>
        /// 不对单动作完成重复计入触发器整体耗时。
        /// </summary>
        public void OnActionExecuted<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, bool wasInterrupted)
        {
            /*
             * 可扩展：按 actionId 统计
             */
        }

        /// <summary>
        /// 不按动作 ID 记录失败；运行器仍负责异常处理。
        /// </summary>
        public void OnActionFailed<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, string errorMessage)
        {
            /*
             * 可扩展：记录错误
             */
        }

        /// <summary>
        /// 打印统计报告
        /// </summary>
        public void PrintReport()
        {
            Log.Info("=== Trigger Performance Report ===");
            foreach (var kvp in _statsByEventName)
            {
                var s = kvp.Value;
                Log.Info($"[{kvp.Key}] Triggered={s.TotalTriggered} Evaluated={s.TotalEvaluated} Executed={s.TotalExecuted} ShortCircuited={s.TotalShortCircuited}");
                Log.Info($"  AvgEvaluate={s.AverageEvaluateTicks:F2}ticks AvgExecute={s.AverageExecuteTicks:F2}ticks");
            }
        }
    }
}

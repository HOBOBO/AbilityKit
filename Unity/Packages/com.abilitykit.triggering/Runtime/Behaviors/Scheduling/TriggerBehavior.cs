using System;
using AbilityKit.Triggering.Runtime.Behavior;
using AbilityKit.Triggering.Runtime.Config.Actions;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Factory;

namespace AbilityKit.Triggering.Runtime.Behavior.Schedule
{
    /// <summary>
    /// 简单触发器行为（瞬时完成）
    /// </summary>
    public class SimpleTriggerBehavior : ISimpleTriggerBehavior
    {
        /// <summary>
        /// 构造时提供的只读配置引用；实际执行状态单独维护。
        /// </summary>
        protected readonly ITriggerPlanConfig _planConfig;
        /// <summary>
        /// 为条件及动作延迟构造行为的工厂。
        /// </summary>
        protected readonly BehaviorFactory _factory;
        /// <summary>
        /// 用于执行期间解析参数值的服务。
        /// </summary>
        protected readonly IValueResolver _valueResolver;
        /// <summary>
        /// 用于取动作或条件委托的登记服务。
        /// </summary>
        protected readonly IActionRegistry _actionRegistry;
        /// <summary>
        /// 将配置描述交给表现层装配的可选工厂。
        /// </summary>
        protected readonly ITriggerCueFactory _cueFactory;

        /// <summary>
        /// 创建行为时提供的计划配置；不代表运行状态。
        /// </summary>
        public ITriggerPlanConfig Config => _planConfig;

        /// <summary>
        /// 保存即时触发配置及所需运行服务，不登记计时动作。
        /// </summary>
        public SimpleTriggerBehavior(
            ITriggerPlanConfig planConfig,
            BehaviorFactory factory,
            IValueResolver valueResolver,
            IActionRegistry actionRegistry,
            ITriggerCueFactory cueFactory)
        {
            _planConfig = planConfig;
            _factory = factory;
            _valueResolver = valueResolver;
            _actionRegistry = actionRegistry;
            _cueFactory = cueFactory;
        }

        /// <summary>
        /// 按当前行为上下文判断是否满足执行条件，不运行计划动作。
        /// </summary>
        public virtual bool Evaluate(IBehaviorContext context)
        {
            var predicate = _planConfig.Predicate;
            if (predicate == null || predicate.IsEmpty)
                return true;

            var predicateBehavior = _factory.CreatePredicate(predicate);
            return predicateBehavior.Evaluate(context);
        }

        /// <summary>
        /// 按计划顺序逐个执行动作，无动作时返回已完成，失败时提前结束。
        /// </summary>
        public virtual BehaviorExecutionResult Execute(IBehaviorContext context)
        {
            var actions = _planConfig.Actions;
            if (actions == null || actions.Count == 0)
                return BehaviorExecutionResult.Completed();

            int executedCount = 0;
            foreach (var actionConfig in actions)
            {
                var actionBehavior = new Actions.ActionBehavior(actionConfig, _valueResolver, _actionRegistry);
                var result = actionBehavior.Execute(context);
                if (result.IsSuccess)
                    executedCount++;
                else if (result.IsInterrupted)
                    return result;
            }

            return BehaviorExecutionResult.Success(executedCount);
        }
    }

    /// <summary>
    /// 延迟触发器行为
    /// </summary>
    public class TimedTriggerBehavior : SimpleTriggerBehavior, ISchedulableBehavior
    {
        /// <summary>
        /// 保存该行为已累计的毫秒时间，供调度推进使用。
        /// </summary>
        protected long _elapsedMs;
        /// <summary>
        /// 记录该行为当前的可调度生命周期状态。
        /// </summary>
        protected EBehaviorState _state;
        /// <summary>
        /// 记录当前调度行为已经执行的次数。
        /// </summary>
        protected int _executionCount;
        /// <summary>
        /// 记录是否已达到首次延迟阈值。
        /// </summary>
        protected bool _delayPassed;

        /// <summary>
        /// 当前生命周期状态，由行为自己的推进方法更新。
        /// </summary>
        public EBehaviorState State => _state;
        /// <summary>
        /// 本行为累计推进的毫秒数。
        /// </summary>
        public long ElapsedMs => _elapsedMs;

        /// <summary>
        /// 将计划装配为由外部增量驱动的兼容定时行为。
        /// </summary>
        public TimedTriggerBehavior(
            ITriggerPlanConfig planConfig,
            BehaviorFactory factory,
            IValueResolver valueResolver,
            IActionRegistry actionRegistry,
            ITriggerCueFactory cueFactory)
            : base(planConfig, factory, valueResolver, actionRegistry, cueFactory)
        {
            _state = EBehaviorState.Idle;
        }

        /// <summary>
        /// 以给定上下文开始由宿主推进的行为。
        /// </summary>
        public void Begin(IBehaviorContext context)
        {
            _state = EBehaviorState.Running;
            _elapsedMs = 0;
            _executionCount = 0;
            _delayPassed = false;
        }

        /// <summary>
        /// 推进一次定时行为；未处于运行状态时不累计时间。
        /// </summary>
        public virtual void Update(float deltaTimeMs, IBehaviorContext context)
        {
            if (_state != EBehaviorState.Running)
                return;

            _elapsedMs += (long)deltaTimeMs;

            var delayMs = _planConfig.Schedule.DurationMs;
            if (!_delayPassed && _elapsedMs >= delayMs)
            {
                _delayPassed = true;
                Execute(context);
            }

            if (_elapsedMs >= delayMs)
            {
                _state = EBehaviorState.Completed;
            }
        }

        /// <summary>
        /// 将行为置于暂停状态或在不允许暂停时保持原状。
        /// </summary>
        public void Pause()
        {
            _state = EBehaviorState.Paused;
        }

        /// <summary>
        /// 恢复行为的运行状态，不在调用处补跑时间。
        /// </summary>
        public void Resume()
        {
            _state = EBehaviorState.Running;
        }

        /// <summary>
        /// 请求终止当前行为；原因用于调用方诊断。
        /// </summary>
        public void Interrupt(string reason)
        {
            _state = EBehaviorState.Interrupted;
        }

        /// <summary>
        /// 记录该行为支持恢复的调度进度，不保存执行委托。
        /// </summary>
        public virtual BehaviorSnapshot CreateSnapshot()
        {
            return new BehaviorSnapshot
            {
                TriggerId = _planConfig.TriggerId,
                BehaviorTypeId = GetType().GetHashCode(),
                ElapsedMs = _elapsedMs,
                ExecutionCount = _executionCount,
                State = _state,
                CustomData = null
            };
        }

        /// <summary>
        /// 以传入快照重置已有行为的进度，不创建或执行子节点。
        /// </summary>
        public virtual void RestoreFromSnapshot(BehaviorSnapshot snapshot)
        {
            _elapsedMs = snapshot.ElapsedMs;
            _executionCount = snapshot.ExecutionCount;
            _state = snapshot.State;
            _delayPassed = _elapsedMs >= _planConfig.Schedule.DurationMs;
        }
    }

    /// <summary>
    /// 周期触发器行为
    /// </summary>
    public class PeriodicTriggerBehavior : TimedTriggerBehavior
    {
        private int _maxExecutions;
        private long _lastExecutionMs;

        /// <summary>
        /// 装配按计划周期重复推进的兼容定时行为。
        /// </summary>
        public PeriodicTriggerBehavior(
            ITriggerPlanConfig planConfig,
            BehaviorFactory factory,
            IValueResolver valueResolver,
            IActionRegistry actionRegistry,
            ITriggerCueFactory cueFactory)
            : base(planConfig, factory, valueResolver, actionRegistry, cueFactory)
        {
            _maxExecutions = planConfig.Schedule.MaxExecutions;
        }

        /// <summary>
        /// 推进周期行为并在满足调度条件时尝试执行。
        /// </summary>
        public override void Update(float deltaTimeMs, IBehaviorContext context)
        {
            if (_state != EBehaviorState.Running)
                return;

            _elapsedMs += (long)deltaTimeMs;

            var delayMs = _planConfig.Schedule.DurationMs;
            var periodMs = _planConfig.Schedule.PeriodMs;

            if (!_delayPassed && _elapsedMs >= delayMs)
            {
                _delayPassed = true;
                _lastExecutionMs = _elapsedMs;
                ExecuteOnce(context);
            }
            else if (_delayPassed)
            {
                var timeSinceLastExecution = _elapsedMs - _lastExecutionMs;
                if (timeSinceLastExecution >= periodMs)
                {
                    if (_maxExecutions < 0 || _executionCount < _maxExecutions)
                    {
                        _lastExecutionMs = _elapsedMs;
                        ExecuteOnce(context);
                    }
                    else
                    {
                        _state = EBehaviorState.Completed;
                    }
                }
            }

            if (_elapsedMs >= _planConfig.Schedule.DurationMs + _planConfig.Schedule.PeriodMs * _maxExecutions)
            {
                _state = EBehaviorState.Completed;
            }
        }

        private BehaviorExecutionResult ExecuteOnce(IBehaviorContext context)
        {
            var result = Execute(context);
            if (result.IsSuccess)
                _executionCount++;
            return result;
        }
    }
}

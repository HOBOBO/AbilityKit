using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Behavior;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Factory;

namespace AbilityKit.Triggering.Runtime.Behavior.Composite
{
    /// <summary>
    /// 组合行为基类
    /// </summary>
    public abstract class CompositeTriggerBehavior : ICompositeBehavior
    {
        /// <summary>
        /// 保留当前组合节点的子行为顺序。
        /// </summary>
        protected readonly List<ITriggerBehavior> _children = new List<ITriggerBehavior>();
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
        /// 当前子行为个数，对应有效索引范围。
        /// </summary>
        public int ChildCount => _children.Count;

        /// <summary>
        /// 装配组合行为所用计划、构造工厂及运行服务，子节点随后加入。
        /// </summary>
        protected CompositeTriggerBehavior(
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
        /// 按从零开始的索引取得子行为。
        /// </summary>
        public ITriggerBehavior GetChild(int index)
        {
            if (index < 0 || index >= _children.Count)
                throw new IndexOutOfRangeException();
            return _children[index];
        }

        /// <summary>
        /// 将子行为追加到组合节点的执行序列。
        /// </summary>
        public void AddChild(ITriggerBehavior child)
        {
            if (child != null)
                _children.Add(child);
        }

        /// <summary>
        /// 移除组合节点中的全部子行为引用。
        /// </summary>
        public void ClearChildren()
        {
            _children.Clear();
        }

        /// <summary>
        /// 没有计划条件时允许执行，否则通过工厂创建并评估条件行为。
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
        /// 使用当前上下文执行行为，并以返回值报告结果。
        /// </summary>
        public abstract BehaviorExecutionResult Execute(IBehaviorContext context);
    }

    /// <summary>
    /// 顺序执行组合行为（Sequence）
    /// 遇到失败停止
    /// </summary>
    public class SequenceBehavior : CompositeTriggerBehavior
    {
        /// <summary>
        /// 构造可顺序加入子行为的兼容组合节点。
        /// </summary>
        public SequenceBehavior(
            ITriggerPlanConfig planConfig,
            BehaviorFactory factory,
            IValueResolver valueResolver,
            IActionRegistry actionRegistry,
            ITriggerCueFactory cueFactory)
            : base(planConfig, factory, valueResolver, actionRegistry, cueFactory)
        {
        }

        /// <summary>
        /// 依次检查和执行子行为；条件不通过或子行为失败时提前返回。
        /// </summary>
        public override BehaviorExecutionResult Execute(IBehaviorContext context)
        {
            int executedCount = 0;
            foreach (var child in _children)
            {
                if (!child.Evaluate(context))
                    return BehaviorExecutionResult.Interrupted("Condition failed");

                var result = child.Execute(context);
                if (!result.IsSuccess)
                    return result;

                executedCount += result.ExecutedCount;
            }

            return BehaviorExecutionResult.Success(executedCount);
        }
    }

    /// <summary>
    /// 选择执行组合行为（Selector）
    /// 选择第一个成功的执行
    /// </summary>
    public class SelectorBehavior : CompositeTriggerBehavior
    {
        /// <summary>
        /// 构造按配置顺序选择子行为的兼容组合节点。
        /// </summary>
        public SelectorBehavior(
            ITriggerPlanConfig planConfig,
            BehaviorFactory factory,
            IValueResolver valueResolver,
            IActionRegistry actionRegistry,
            ITriggerCueFactory cueFactory)
            : base(planConfig, factory, valueResolver, actionRegistry, cueFactory)
        {
        }

        /// <summary>
        /// 尝试通过条件检查的分支，返回第一个成功结果；无成功分支时返回中断。
        /// </summary>
        public override BehaviorExecutionResult Execute(IBehaviorContext context)
        {
            foreach (var child in _children)
            {
                if (!child.Evaluate(context))
                    continue;

                var result = child.Execute(context);
                if (result.IsSuccess)
                    return result;
            }

            return BehaviorExecutionResult.Interrupted("All children failed");
        }
    }

    /// <summary>
    /// 并行执行组合行为（Parallel）
    /// 所有子行为并行执行
    /// </summary>
    public class ParallelBehavior : CompositeTriggerBehavior, ISchedulableBehavior
    {
        private long _elapsedMs;
        private EBehaviorState _state;
        private int _executedCount;

        /// <summary>
        /// 当前生命周期状态，由行为自己的推进方法更新。
        /// </summary>
        public EBehaviorState State => _state;
        /// <summary>
        /// 本行为累计推进的毫秒数。
        /// </summary>
        public long ElapsedMs => _elapsedMs;

        /// <summary>
        /// 构造可逐步推进多个子行为的兼容组合节点，不创建线程。
        /// </summary>
        public ParallelBehavior(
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
            _executedCount = 0;

            foreach (var child in _children)
            {
                if (child is ISchedulableBehavior schedulable)
                    schedulable.Begin(context);
            }
        }

        /// <summary>
        /// 使用传入的毫秒增量推进当前状态及到期动作。
        /// </summary>
        public void Update(float deltaTimeMs, IBehaviorContext context)
        {
            if (_state != EBehaviorState.Running)
                return;

            _elapsedMs += (long)deltaTimeMs;

            bool allCompleted = true;
            foreach (var child in _children)
            {
                if (child is ISchedulableBehavior schedulable)
                {
                    if (schedulable.State == EBehaviorState.Running)
                    {
                        schedulable.Update(deltaTimeMs, context);
                        allCompleted = false;
                    }
                }
            }

            if (allCompleted)
                _state = EBehaviorState.Completed;
        }

        /// <summary>
        /// 将行为置于暂停状态或在不允许暂停时保持原状。
        /// </summary>
        public void Pause() => _state = EBehaviorState.Paused;
        /// <summary>
        /// 恢复行为的运行状态，不在调用处补跑时间。
        /// </summary>
        public void Resume() => _state = EBehaviorState.Running;
        /// <summary>
        /// 请求终止当前行为；原因用于调用方诊断。
        /// </summary>
        public void Interrupt(string reason) => _state = EBehaviorState.Interrupted;

        /// <summary>
        /// 记录该行为支持恢复的调度进度，不保存执行委托。
        /// </summary>
        public BehaviorSnapshot CreateSnapshot()
        {
            return new BehaviorSnapshot
            {
                TriggerId = _planConfig.TriggerId,
                BehaviorTypeId = GetType().GetHashCode(),
                ElapsedMs = _elapsedMs,
                ExecutionCount = _executedCount,
                State = _state
            };
        }

        /// <summary>
        /// 以传入快照重置已有行为的进度，不创建或执行子节点。
        /// </summary>
        public void RestoreFromSnapshot(BehaviorSnapshot snapshot)
        {
            _elapsedMs = snapshot.ElapsedMs;
            _executedCount = snapshot.ExecutionCount;
            _state = snapshot.State;
        }

        /// <summary>
        /// 启动兼容并列行为并返回零次执行的成功结果，后续推进由宿主负责。
        /// </summary>
        public override BehaviorExecutionResult Execute(IBehaviorContext context)
        {
            Begin(context);
            return BehaviorExecutionResult.Success(0);
        }
    }
}

using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Collections;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 在一次执行内按集合索引逐项遍历，最多处理配置的项数。
    /// 每项先写入黑板再执行子节点；写入或子节点失败时结束，不撤销已处理项的副作用。
    /// </summary>
    public sealed class ForEachTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;
        private readonly NumericValueRef _collection;
        private readonly BlackboardWriteTarget _itemTarget;
        private readonly int _maxIterations;

        /// <summary>
        /// 集合遍历节点的诊断名称。
        /// </summary>
        public override string Name => "ForEach";
        /// <summary>
        /// 标识为集合遍历节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.ForEach;
        /// <summary>
        /// 写入当前元素后执行的子节点；为空时跳过遍历。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;
        /// <summary>
        /// 执行时求值为集合句柄的数值引用，不是集合本身。
        /// </summary>
        public NumericValueRef Collection => _collection;
        /// <summary>
        /// 每轮用于写入元素的黑板目标；子节点通过该目标读取本轮元素。
        /// </summary>
        public BlackboardWriteTarget ItemTarget => _itemTarget;
        /// <summary>
        /// 最大遍历项数；非正值在执行时报告失败。
        /// </summary>
        public int MaxIterations => _maxIterations;

        /// <summary>
        /// 保存集合引用、写入目标和子节点；构造时不解析集合或写入黑板。
        /// </summary>
        public ForEachTriggerPlanExecutable(
            NumericValueRef collection,
            in BlackboardWriteTarget itemTarget,
            ITriggerPlanExecutable child,
            int maxIterations,
            ITriggerPlanCondition condition = null,
            float weight = 1f)
            : base(condition, weight)
        {
            _collection = collection;
            _itemTarget = itemTarget;
            _child = child;
            _maxIterations = maxIterations;
        }

        /// <summary>
        /// 解析集合句柄并逐项写入当前值，再执行子节点。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (_child == null)
                return TriggerPlanExecutionResult.Skipped("ForEach child is empty");
            if (_maxIterations <= 0)
                return TriggerPlanExecutionResult.Failed("ForEach maxIterations must be greater than zero");
            if (ctx.Collections == null)
                return TriggerPlanExecutionResult.Failed("ForEach collection resolver is unavailable");
            if (!NumericValueRefResolver.TryResolve(in _collection, in args, in ctx, out var handleNumber) ||
                !TriggerCollectionHandle.TryFromNumber(handleNumber, out var handle))
                return TriggerPlanExecutionResult.Failed("ForEach collection handle could not be resolved");
            if (!ctx.Collections.TryResolve(handle, out var collection) || collection == null)
                return TriggerPlanExecutionResult.Failed($"ForEach collection was not found: {handle}");

            var result = TriggerPlanExecutionResult.None;
            var count = collection.Count < _maxIterations ? collection.Count : _maxIterations;
            for (var i = 0; i < count; i++)
            {
                if (ShouldStop(in ctx)) return result;
                if (!collection.TryGetValue(i, out var value))
                    return TriggerPlanExecutionResult.Failed($"ForEach collection failed to read index {i}");
                if (!TryWriteCurrentValue(in ctx, in value, out var writeError))
                    return TriggerPlanExecutionResult.Failed("ForEach item write failed: " + writeError);

                var childResult = _child.Execute(args, in ctx);
                if (childResult.IsFailed) return childResult;
                result = result.Merge(childResult);
            }

            return result;
        }

        private bool TryWriteCurrentValue<TCtx>(
            in ExecCtx<TCtx> ctx,
            in TriggerCollectionValue value,
            out string error)
        {
            switch (value.Kind)
            {
                case TriggerCollectionValueKind.Number:
                    return BlackboardMutation.TrySetNumeric(ctx.Blackboards, in _itemTarget, value.Number, out error);
                case TriggerCollectionValueKind.Boolean:
                    return BlackboardMutation.TrySetBool(ctx.Blackboards, in _itemTarget, value.Boolean, out error);
                case TriggerCollectionValueKind.String:
                    return BlackboardMutation.TrySetString(ctx.Blackboards, in _itemTarget, value.String, out error);
                default:
                    error = $"Unsupported collection value kind: {value.Kind}.";
                    return false;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Registry;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 配置到可执行节点的正式转换器。
    /// 仅接受 TypeName 驱动的正式配置；TypeId 兼容路径已移除。
    /// </summary>
    public sealed class ConfigToExecutableConverter
    {
        private readonly ExecutableConverterStrategyRegistry _strategyRegistry;
        private readonly IExecutableConverterStrategy _defaultStrategy;

        /// <summary>
        /// 转换动作节点时查找执行委托使用的动作注册表。
        /// </summary>
        public ActionRegistry Actions { get; }

        /// <summary>
        /// 装配兼容配置转换所需的动作注册表及转换策略。
        /// </summary>
        public ConfigToExecutableConverter()
            : this(ExecutableConverterStrategyRegistry.Default, null, null)
        {
        }

        /// <summary>
        /// 装配兼容配置转换所需的动作注册表及转换策略。
        /// </summary>
        public ConfigToExecutableConverter(ExecutableConverterStrategyRegistry strategyRegistry = null, IExecutableConverterStrategy defaultStrategy = null, ActionRegistry actions = null)
        {
            _strategyRegistry = strategyRegistry ?? ExecutableConverterStrategyRegistry.Default;
            _defaultStrategy = defaultStrategy;
            Actions = actions;
        }

        /// <summary>
        /// 根据兼容配置选择策略并构造执行节点，不运行节点。
        /// </summary>
        public ISimpleExecutable Convert(ExecutableConfig config)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));

            if (!string.IsNullOrWhiteSpace(config.TypeName))
                return ConvertByTypeName(config);

            if (config.TypeId > 0)
                throw new NotSupportedException($"Executable config typeId={config.TypeId} is not supported by the formal triggering runtime. Use a formal TypeName instead.");

            throw new InvalidOperationException("Executable config must specify a formal executable TypeName.");
        }

        /// <summary>
        /// 按配置顺序转换各个节点并组合为顺序执行器。
        /// </summary>
        public ISimpleExecutable ConvertToSequence(List<ExecutableConfig> children)
        {
            var sequence = new SequenceExecutable();
            if (children == null)
                return sequence;

            foreach (var childConfig in children)
            {
                var child = Convert(childConfig);
                if (child != null)
                    sequence.Add(child);
            }

            return sequence;
        }

        /// <summary>
        /// 把旧式条件描述转换为动作上下文可执行的条件。
        /// </summary>
        public ICondition ConvertCondition(ConditionConfig condition)
        {
            if (condition == null)
                return null;

            var normalized = condition.TypeName?.Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "payloadcompare":
                    return new PayloadCompareCondition();
                case "not":
                    return new NotCondition();
                case "and":
                    return new AndCondition();
                case "or":
                    return new OrCondition();
                case "numericcompare":
                    return new NumericCompareCondition();
                case "const":
                    return new ConstCondition();
                default:
                    throw new NotSupportedException($"Condition TypeName '{condition.TypeName}' is not supported by the formal triggering runtime.");
            }
        }

        /// <summary>
        /// 将序列化值来源及选项转换为运行时数值引用。
        /// </summary>
        public NumericValueRef ConvertNumericValueRef(NumericValueRefDto valueRef)
        {
            switch (valueRef.Kind)
            {
                case "Const":
                    return NumericValueRef.Const(valueRef.ConstValue);
                case "Var":
                    return NumericValueRef.Var(valueRef.DomainId, valueRef.Key);
                case "Blackboard":
                    return NumericValueRef.Blackboard(valueRef.BoardId, valueRef.KeyId);
                case "PayloadField":
                    return NumericValueRef.PayloadField(valueRef.FieldId);
                case "Expr":
                    return NumericValueRef.Expr(valueRef.ExprText);
                default:
                    return default;
            }
        }

        /// <summary>
        /// 将已有节点和调度描述组合为兼容调度包装器。
        /// </summary>
        public ScheduleConfig ConvertSchedule(ScheduleConfig schedule)
        {
            return schedule;
        }

        /// <summary>
        /// 使用动作上下文求多路节点所需的选择索引。
        /// </summary>
        public object EvaluateValueSelector(object selector, object ctx)
        {
            return selector;
        }

        /// <summary>
        /// 把支持的比较符号或名称归一为比较操作，未知文本按等于处理。
        /// </summary>
        public static ECompareOp ParseCompareOp(string compareOp)
        {
            if (string.IsNullOrWhiteSpace(compareOp))
                return ECompareOp.Equal;

            switch (compareOp.Trim().ToLowerInvariant())
            {
                case "eq":
                case "equal":
                    return ECompareOp.Equal;
                case "ne":
                case "notequal":
                    return ECompareOp.NotEqual;
                case "gt":
                case "greaterthan":
                    return ECompareOp.GreaterThan;
                case "ge":
                case "greaterthanorequal":
                    return ECompareOp.GreaterThanOrEqual;
                case "lt":
                case "lessthan":
                    return ECompareOp.LessThan;
                case "le":
                case "lessthanorequal":
                    return ECompareOp.LessThanOrEqual;
                default:
                    return ECompareOp.Equal;
            }
        }

        private ISimpleExecutable ConvertByTypeName(ExecutableConfig config)
        {
            var normalized = config.TypeName.Trim().ToLowerInvariant();
            var strategy = _strategyRegistry != null && _strategyRegistry.TryGetByTypeName(normalized, out var matched)
                ? matched
                : _defaultStrategy;

            if (strategy == null)
                throw new NotSupportedException($"Executable TypeName '{config.TypeName}' is not supported by the formal triggering runtime. Use Runtime.Plan executables or registered action logic instead.");

            return strategy.Convert(config, this);
        }

    }
}

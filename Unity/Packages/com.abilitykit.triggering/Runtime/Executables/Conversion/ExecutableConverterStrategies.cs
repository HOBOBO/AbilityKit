using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Executable;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// Executable 转换策略接口。
    /// 定义从 Config 转换到 Executable 的抽象边界。
    /// </summary>
    public interface IExecutableConverterStrategy
    {
        /// <summary>
        /// 此策略处理的类型 ID；0 表示不通过 ID 处理。
        /// </summary>
        int TypeId { get; }

        /// <summary>
        /// 此策略处理的类型名称（null 表示不通过名称处理）。
        /// </summary>
        string TypeName { get; }

        /// <summary>
        /// 是否可以处理此配置。
        /// </summary>
        bool CanHandle(ExecutableConfig config);

        /// <summary>
        /// 将配置转换为 Executable
        /// </summary>
        ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter);
    }

    /// <summary>
    /// Executable 转换策略基类
    /// 提供通用功能
    /// </summary>
    public abstract class ExecutableConverterStrategyBase : IExecutableConverterStrategy
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public virtual int TypeId => 0;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public virtual string TypeName => null;

        /// <summary>
        /// 判断配置类型或结构是否可由此策略转换，不执行节点。
        /// </summary>
        public virtual bool CanHandle(ExecutableConfig config)
        {
            if (TypeId > 0 && config.TypeId == TypeId)
                return true;
            if (!string.IsNullOrEmpty(TypeName) && TypeName.Equals(config.TypeName, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        /// <summary>
        /// 使用传入转换器递归处理当前配置并返回兼容节点。
        /// </summary>
        public abstract ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter);

        /// <summary>
        /// 按配置次序转换子项并装入同一顺序节点。
        /// </summary>
        protected static SequenceExecutable ConvertChildrenToSequence(
            ConfigToExecutableConverter converter,
            ExecutableConfig config)
        {
            var sequence = new SequenceExecutable();
            if (config.Children != null)
            {
                foreach (var childConfig in config.Children)
                {
                    var child = converter.Convert(childConfig);
                    if (child != null)
                        sequence.Add(child);
                }
            }
            return sequence;
        }

        /// <summary>
        /// 使用同一转换器转换子节点配置，保持递归策略一致。
        /// </summary>
        protected static ISimpleExecutable ConvertChildToExecutable(
            ConfigToExecutableConverter converter,
            ExecutableConfig config)
        {
            return converter.Convert(config);
        }
    }

    /// <summary>
    /// 复合行为转换策略基类（用于 Sequence、Selector、Parallel 等）。
    /// </summary>
    public abstract class CompositeExecutableStrategyBase : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 构造尚未应用配置或子项的兼容组合节点。
        /// </summary>
        protected abstract ISimpleExecutable CreateExecutable();

        /// <summary>
        /// 为已创建的组合节点应用配置字段，子项另行转换。
        /// </summary>
        protected virtual void ApplyConfig(ISimpleExecutable executable, ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            /*
             * 子类可重写以添加额外的配置应用逻辑
             */
        }

        /// <summary>
        /// 使用传入转换器递归处理当前配置并返回兼容节点。
        /// </summary>
        public override sealed ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var executable = CreateExecutable();
            if (config.Children != null)
            {
                foreach (var childConfig in config.Children)
                {
                    var child = converter.Convert(childConfig);
                    if (child != null)
                        AddChild(executable, child);
                }
            }
            ApplyConfig(executable, config, converter);
            return executable;
        }

        /// <summary>
        /// 按转换结果把一个子节点加入适用的父节点实例。
        /// </summary>
        protected virtual void AddChild(ISimpleExecutable parent, ISimpleExecutable child) { }
    }

    /// <summary>
    /// Sequence 转换策略
    /// </summary>
    public sealed class SequenceExecutableStrategy : CompositeExecutableStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Sequence;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "sequence";

        /// <summary>
        /// 构造尚未应用配置或子项的兼容组合节点。
        /// </summary>
        protected override ISimpleExecutable CreateExecutable() => new SequenceExecutable();

        /// <summary>
        /// 按转换结果把一个子节点加入适用的父节点实例。
        /// </summary>
        protected override void AddChild(ISimpleExecutable parent, ISimpleExecutable child)
        {
            if (parent is SequenceExecutable seq)
                seq.Add(child);
        }
    }

    /// <summary>
    /// Selector 转换策略
    /// </summary>
    public sealed class SelectorExecutableStrategy : CompositeExecutableStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Selector;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "selector";

        /// <summary>
        /// 构造尚未应用配置或子项的兼容组合节点。
        /// </summary>
        protected override ISimpleExecutable CreateExecutable() => new SelectorExecutable();

        /// <summary>
        /// 按转换结果把一个子节点加入适用的父节点实例。
        /// </summary>
        protected override void AddChild(ISimpleExecutable parent, ISimpleExecutable child)
        {
            if (parent is SelectorExecutable sel)
                sel.Add(child);
        }
    }

    /// <summary>
    /// Parallel 转换策略
    /// </summary>
    public sealed class ParallelExecutableStrategy : CompositeExecutableStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Parallel;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "parallel";

        /// <summary>
        /// 构造尚未应用配置或子项的兼容组合节点。
        /// </summary>
        protected override ISimpleExecutable CreateExecutable() => new ParallelExecutable();

        /// <summary>
        /// 按转换结果把一个子节点加入适用的父节点实例。
        /// </summary>
        protected override void AddChild(ISimpleExecutable parent, ISimpleExecutable child)
        {
            if (parent is ParallelExecutable parallel)
                parallel.Add(child);
        }
    }

    /// <summary>
    /// RandomSelector 转换策略
    /// </summary>
    public sealed class RandomSelectorExecutableStrategy : CompositeExecutableStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.RandomSelector;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "randomselector";

        /// <summary>
        /// 当前兼容实现返回普通选择节点，不会抽取随机分支。
        /// </summary>
        protected override ISimpleExecutable CreateExecutable() => new SelectorExecutable();

        /// <summary>
        /// 按转换结果把一个子节点加入适用的父节点实例。
        /// </summary>
        protected override void AddChild(ISimpleExecutable parent, ISimpleExecutable child)
        {
            if (parent is SelectorExecutable selector) selector.Children.Add(child);
        }
    }

    /// <summary>
    /// Repeat 转换策略
    /// </summary>
    public sealed class RepeatExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Repeat;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "repeat";

        /// <summary>
        /// 组装重复次数及相应循环体并返回旧式重复节点。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var repeat = new RepeatExecutable();
            if (config.Children != null && config.Children.Count > 0)
            {
                repeat.Child = converter.ConvertToSequence(config.Children);
            }
            return repeat;
        }
    }

    /// <summary>
    /// If 转换策略
    /// </summary>
    public sealed class IfExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.If;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "if";

        /// <summary>
        /// 转换单条件以及条件通过时执行的主体。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            ICondition condition = null;
            if (config.Condition != null)
                condition = converter.ConvertCondition(config.Condition);
            ISimpleExecutable body = null;
            if (config.Children != null && config.Children.Count > 0)
                body = converter.ConvertToSequence(config.Children);
            return new IfExecutable { Condition = condition, Body = body };
        }
    }

    /// <summary>
    /// IfElse 转换策略
    /// </summary>
    public sealed class IfElseExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.IfElse;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "ifelse";

        /// <summary>
        /// 匹配明确的条件分支类型，也接受策略支持的条件分支结构。
        /// </summary>
        public override bool CanHandle(ExecutableConfig config)
        {
            return base.CanHandle(config) ||
                   config.TypeName?.Equals("elseif", StringComparison.OrdinalIgnoreCase) == true;
        }

        /// <summary>
        /// 按配置顺序装配条件分支和可选默认主体。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var ifElse = new IfElseExecutable();
            if (config.Children != null)
            {
                foreach (var childConfig in config.Children)
                {
                    if (childConfig.TypeId == TypeIdRegistry.Executable.If ||
                        childConfig.TypeName?.Equals("if", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        ICondition condition = null;
                        if (childConfig.Condition != null)
                            condition = converter.ConvertCondition(childConfig.Condition);
                        ISimpleExecutable body = null;
                        if (childConfig.Children != null && childConfig.Children.Count > 0)
                            body = converter.ConvertToSequence(childConfig.Children);
                        ifElse.If(condition, body);
                    }
                    else if (childConfig.TypeName?.Equals("else", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        ISimpleExecutable body = null;
                        if (childConfig.Children != null && childConfig.Children.Count > 0)
                            body = converter.ConvertToSequence(childConfig.Children);
                        ifElse.Else(body);
                    }
                }
            }
            return ifElse;
        }
    }

    /// <summary>
    /// Switch 转换策略
    /// </summary>
    public sealed class SwitchExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Switch;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "switch";

        /// <summary>
        /// 匹配类型标识或带多路分支描述的配置。
        /// </summary>
        public override bool CanHandle(ExecutableConfig config)
        {
            return base.CanHandle(config) || config.Switch != null;
        }

        /// <summary>
        /// 将选择器、候选项和默认项装配为兼容多路节点。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var switchExec = new SwitchExecutable();
            if (config.Switch != null)
            {
                if (!string.IsNullOrEmpty(config.Switch.ValueSelector))
                    switchExec.ValueSelector = ctx => System.Convert.ToInt32(converter.EvaluateValueSelector(config.Switch.ValueSelector, ctx));
                if (config.Switch.Cases != null)
                {
                    foreach (var caseConfig in config.Switch.Cases)
                    {
                        ISimpleExecutable body = null;
                        if (caseConfig.Body != null)
                            body = converter.Convert(caseConfig.Body);
                        switchExec.Add(body);
                    }
                }
                if (config.Switch.DefaultCase != null)
                    switchExec.Default(converter.Convert(config.Switch.DefaultCase));
            }
            return switchExec;
        }
    }

    /// <summary>
    /// ActionCall 转换策略
    /// </summary>
    public sealed class ActionCallExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.ActionCall;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "actioncall";

        /// <summary>
        /// 匹配动作调用类型或能够识别的动作调用描述。
        /// </summary>
        public override bool CanHandle(ExecutableConfig config)
        {
            return base.CanHandle(config) ||
                   config.TypeName?.Equals("action", StringComparison.OrdinalIgnoreCase) == true ||
                   config.ActionCall.HasValue;
        }

        /// <summary>
        /// 解析动作描述并尝试创建带已绑定委托的动作节点。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var actionConfig = config.ActionCall.Value;
            var actionId = new ActionId(actionConfig.ActionId);

            var arg0 = converter.ConvertNumericValueRef(actionConfig.Arg0);
            var arg1 = converter.ConvertNumericValueRef(actionConfig.Arg1);

            if (converter.Actions == null)
            {
                throw new InvalidOperationException($"ActionCall executable conversion requires an ActionRegistry. actionId={actionId}");
            }

            return ActionDelegateFactory.Create(actionId, arg0, arg1, converter.Actions);
        }
    }

    /// <summary>
    /// Delay 转换策略
    /// </summary>
    public sealed class DelayExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Delay;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "delay";

        /// <summary>
        /// 匹配延迟类型或策略支持的延迟描述。
        /// </summary>
        public override bool CanHandle(ExecutableConfig config)
        {
            return base.CanHandle(config) || config.Delay.HasValue;
        }

        /// <summary>
        /// 创建记录延迟毫秒数的兼容延迟节点。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var delayConfig = config.Delay.Value;
            return new DelayExecutable { DelayMs = delayConfig.DelayMs };
        }
    }

    /// <summary>
    /// Schedule 转换策略
    /// </summary>
    public sealed class ScheduleExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 该策略匹配的数值类型标识；基础策略未指定时返回零。
        /// </summary>
        public override int TypeId => TypeIdRegistry.Executable.Timed;
        /// <summary>
        /// 该策略匹配的配置类别名称；基础策略未指定时为空引用。
        /// </summary>
        public override string TypeName => "schedule";

        /// <summary>
        /// 识别需要装配兼容调度包装器的配置。
        /// </summary>
        public override bool CanHandle(ExecutableConfig config)
        {
            return base.CanHandle(config) ||
                   !string.IsNullOrEmpty(config.Schedule.ScheduleMode);
        }

        /// <summary>
        /// 转换被包装的节点并附加兼容调度描述。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            var inner = config.Children != null && config.Children.Count > 0
                ? converter.ConvertToSequence(config.Children)
                : new SequenceExecutable();

            if (config.Schedule.ScheduleMode?.Equals("periodic", StringComparison.OrdinalIgnoreCase) == true)
                return ScheduledExecutableFactory.WrapPeriodic(inner, config.Schedule.PeriodMs, config.Schedule.MaxExecutions);

            if (config.Schedule.ScheduleMode?.Equals("external", StringComparison.OrdinalIgnoreCase) == true)
                return ScheduledExecutableFactory.WrapExternal(inner);

            return ScheduledExecutableFactory.WrapTimed(inner, config.Schedule.DurationMs);
        }
    }

    /// <summary>
    /// 推断型转换策略（当没有指定类型时，根据配置内容推断）
    /// </summary>
    public sealed class InferenceExecutableStrategy : ExecutableConverterStrategyBase
    {
        /// <summary>
        /// 作为末尾回退策略接受待推断配置。
        /// </summary>
        public override bool CanHandle(ExecutableConfig config)
        {
            return config.TypeId == 0 && string.IsNullOrEmpty(config.TypeName);
        }

        /// <summary>
        /// 根据配置形状推断兼容节点；不会把它注册到正式计划执行链。
        /// </summary>
        public override ISimpleExecutable Convert(ExecutableConfig config, ConfigToExecutableConverter converter)
        {
            if (config.Children != null && config.Children.Count > 0)
                return ConvertChildrenToSequence(converter, config);
            if (config.ActionCall.HasValue)
                return new ActionCallExecutableStrategy().Convert(config, converter);
            if (config.Delay.HasValue)
                return new DelayExecutableStrategy().Convert(config, converter);
            if (config.Switch != null)
                return new SwitchExecutableStrategy().Convert(config, converter);
            if (!string.IsNullOrEmpty(config.Schedule.ScheduleMode))
                return new ScheduleExecutableStrategy().Convert(config, converter);
            return new SequenceExecutable();
        }
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Triggering.Runtime.Plan.Json
{
    /// <summary>
    /// 展开单条记录的执行节点引用并构造执行树；值与模板解释由记录级转换器提供。
    /// </summary>
    internal sealed class TriggerPlanExecutionNodeConverter
    {
        private readonly TriggerPlanJsonValueConverter _values;
        private readonly TriggerPlanExecutionNodeReferenceResolver _referenceResolver;
        private static readonly Dictionary<ETriggerPlanExecutableKind, ExecutionNodeConverterBase> _executionNodeConverters = BuildExecutionNodeConverters();

        private TriggerPlanExecutionNodeConverter(
            in TriggerPlanJsonValueConverter values, TriggerPlanExecutionNodeReferenceCatalog referenceCatalog)
        {
            _values = values;
            _referenceResolver = new TriggerPlanExecutionNodeReferenceResolver(referenceCatalog);
        }

        /// <summary>
        /// 显式执行树按需读取引用索引；回退树复用本条记录的动作值，单独复制可写参数字典。
        /// </summary>
        internal static ITriggerPlanExecutable ConvertExecutionRoot(
            TriggerPlanJsonDatabase.TriggerPlanDto dto,
            ActionCallPlan[] actions,
            in TriggerPlanJsonValueConverter values,
            Lazy<TriggerPlanExecutionNodeReferenceCatalog> referenceCatalog)
        {
            if (dto.ExecutionRoot != null)
            {
                var converter = new TriggerPlanExecutionNodeConverter(in values, referenceCatalog.Value);
                return converter.ConvertExecutionNode(dto.ExecutionRoot);
            }

            if (actions.Length == 0)
            {
                return null;
            }

            var children = new ITriggerPlanExecutable[actions.Length];
            for (int i = 0; i < actions.Length; i++)
            {
                var action = actions[i];
                if (action.Args != null)
                {
                    var args = new Dictionary<string, ActionArgValue>(action.Args, action.Args.Comparer);
                    action = new ActionCallPlan(action.Id, action.Arity, action.Arg0, action.Arg1, args,
                        action.ScheduleMode, action.ScheduleParam, action.MaxExecutions, action.CanBeInterrupted,
                        action.ExecutionPolicy, action.RetryMaxRetries, action.RetryDelayMs, action.Cue);
                }
                children[i] = new ActionCallTriggerPlanExecutable(action, i);
            }

            return new SequenceTriggerPlanExecutable(children);
        }

        private ITriggerPlanExecutable ConvertExecutionNode(TriggerPlanJsonDatabase.ExecutionNodeDto dto)
        {
            if (dto == null)
            {
                return null;
            }

            var pathDepth = _referenceResolver.PathDepth;
            try
            {
                dto = _referenceResolver.Resolve(dto);
                if (!Enum.TryParse<ETriggerPlanExecutableKind>(NormalizeKind(dto.Kind), true, out var kind))
                {
                    throw new InvalidOperationException($"Execution node kind not supported: {dto.Kind}");
                }

                if (!_executionNodeConverters.TryGetValue(kind, out var converter) || converter == null)
                {
                    throw new InvalidOperationException($"Execution node kind not supported: {kind}");
                }

                return converter.Convert(this, dto);
            }
            finally
            {
                _referenceResolver.RestorePath(pathDepth);
            }
        }

        private ITriggerPlanExecutable[] ConvertExecutionNodes(List<TriggerPlanJsonDatabase.ExecutionNodeDto> dtos)
        {
            if (dtos == null || dtos.Count == 0)
            {
                return Array.Empty<ITriggerPlanExecutable>();
            }

            var nodes = new ITriggerPlanExecutable[dtos.Count];
            for (int i = 0; i < dtos.Count; i++)
            {
                nodes[i] = ConvertExecutionNode(dtos[i]);
            }

            return nodes;
        }

        private static ITriggerPlanExecutable BuildBranch(ITriggerPlanExecutable[] children)
        {
            if (children == null || children.Length == 0)
            {
                return null;
            }

            return children.Length == 1 ? children[0] : new SequenceTriggerPlanExecutable(children);
        }

        private static Dictionary<ETriggerPlanExecutableKind, ExecutionNodeConverterBase> BuildExecutionNodeConverters()
        {
            return new Dictionary<ETriggerPlanExecutableKind, ExecutionNodeConverterBase>
            {
                [ETriggerPlanExecutableKind.Action] = new ActionExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Sequence] = new SequenceExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Selector] = new SelectorExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Random] = new RandomExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Parallel] = new ParallelExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.If] = new IfExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Repeat] = new RepeatExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Until] = new UntilExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.ForEach] = new ForEachExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Invert] = new InvertExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Succeed] = new SucceedExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Fail] = new FailExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Scheduled] = new ScheduledExecutionNodeConverter(),
                [ETriggerPlanExecutableKind.Metadata] = new MetadataExecutionNodeConverter()
            };
        }

        private static string NormalizeKind(string kind)
        {
            if (string.IsNullOrEmpty(kind))
            {
                return nameof(ETriggerPlanExecutableKind.Sequence);
            }

            switch (kind.Trim().ToLowerInvariant())
            {
                case "action":
                    return nameof(ETriggerPlanExecutableKind.Action);
                case "sequence":
                case "seq":
                    return nameof(ETriggerPlanExecutableKind.Sequence);
                case "selector":
                case "select":
                    return nameof(ETriggerPlanExecutableKind.Selector);
                case "random":
                case "random_selector":
                case "randomselector":
                    return nameof(ETriggerPlanExecutableKind.Random);
                case "if":
                case "ifelse":
                case "if_else":
                    return nameof(ETriggerPlanExecutableKind.If);
                case "parallel":
                case "all":
                    return nameof(ETriggerPlanExecutableKind.Parallel);
                case "repeat":
                case "loop":
                    return nameof(ETriggerPlanExecutableKind.Repeat);
                case "until":
                case "repeat_until":
                case "repeatuntil":
                    return nameof(ETriggerPlanExecutableKind.Until);
                case "foreach":
                case "for_each":
                    return nameof(ETriggerPlanExecutableKind.ForEach);
                case "invert":
                case "not":
                    return nameof(ETriggerPlanExecutableKind.Invert);
                case "succeed":
                case "success":
                case "always_success":
                case "alwayssuccess":
                    return nameof(ETriggerPlanExecutableKind.Succeed);
                case "fail":
                case "failure":
                case "always_fail":
                case "alwaysfail":
                    return nameof(ETriggerPlanExecutableKind.Fail);
                case "scheduled":
                case "schedule":
                case "timed":
                case "periodic":
                    return nameof(ETriggerPlanExecutableKind.Scheduled);
                case "metadata":
                case "decorator":
                case "tags":
                case "tag":
                case "modifiers":
                case "modifier":
                case "stack":
                case "hierarchy":
                case "capability":
                case "duration":
                case "continuous":
                    return nameof(ETriggerPlanExecutableKind.Metadata);
                default:
                    return kind;
            }
        }

        /// <summary>
        /// 为具体 JSON 节点种类提供统一转换骨架，将子节点转换委托给当前转换上下文。
        /// </summary>
        private abstract class ExecutionNodeConverterBase
        {
            public abstract ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto);

            protected static ITriggerPlanCondition Condition(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return TriggerPlanJsonPredicateConverter.ConvertCondition(dto.Condition, in context._values);
            }

            protected static ITriggerPlanExecutable[] Children(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return context.ConvertExecutionNodes(dto.Children);
            }

            protected static ITriggerPlanExecutable Branch(ITriggerPlanExecutable[] children)
            {
                return BuildBranch(children);
            }
        }

        /// <summary>
        /// 把动作节点描述转换为执行树动作叶子。
        /// </summary>
        private sealed class ActionExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                if (dto.Action == null)
                {
                    throw new InvalidOperationException("Action execution node requires Action payload.");
                }

                return new ActionCallTriggerPlanExecutable(
                    TriggerPlanJsonActionConverter.ConvertAction(dto.Action, in context._values),
                    originalActionIndex: -1,
                    condition: Condition(context, dto),
                    weight: dto.Weight);
            }
        }

        /// <summary>
        /// 把有序子列表转换为顺序执行节点。
        /// </summary>
        private sealed class SequenceExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new SequenceTriggerPlanExecutable(Children(context, dto), Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 将候选子列表转换为按顺序尝试的选择节点。
        /// </summary>
        private sealed class SelectorExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new SelectorTriggerPlanExecutable(Children(context, dto), Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 将子列表与权重转换为随机选择节点。
        /// </summary>
        private sealed class RandomExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new RandomTriggerPlanExecutable(Children(context, dto), Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 将描述转换为在同一调用内遍历的并列节点。
        /// </summary>
        private sealed class ParallelExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new ParallelTriggerPlanExecutable(Children(context, dto), Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 将条件、通过分支与备选分支装配为判断节点。
        /// </summary>
        private sealed class IfExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new IfTriggerPlanExecutable(
                    Condition(context, dto),
                    Branch(Children(context, dto)),
                    Branch(context.ConvertExecutionNodes(dto.ElseChildren)),
                    guardCondition: null,
                    weight: dto.Weight);
            }
        }

        /// <summary>
        /// 解析固定轮数和子节点并装配循环。
        /// </summary>
        private sealed class RepeatExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new RepeatTriggerPlanExecutable(Branch(Children(context, dto)), dto.Count, Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 解析终止条件、轮数上限及循环体。
        /// </summary>
        private sealed class UntilExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new UntilTriggerPlanExecutable(
                    Branch(Children(context, dto)),
                    TriggerPlanJsonPredicateConverter.ConvertCondition(dto.UntilCondition, in context._values),
                    dto.MaxIterations,
                    Condition(context, dto),
                    dto.Weight);
            }
        }

        /// <summary>
        /// 解析集合引用、黑板写入目标及每项执行的子节点。
        /// </summary>
        private sealed class ForEachExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                var target = context._values.ConvertBlackboardTarget(dto.ItemTarget, "itemTarget");
                return new ForEachTriggerPlanExecutable(
                    context._values.ConvertNumeric(dto.Collection),
                    in target,
                    Branch(Children(context, dto)),
                    dto.MaxIterations,
                    Condition(context, dto),
                    dto.Weight);
            }
        }

        /// <summary>
        /// 装配反转子节点结果的包装节点。
        /// </summary>
        private sealed class InvertExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new InvertTriggerPlanExecutable(Branch(Children(context, dto)), Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 装配显式成功的结果包装节点。
        /// </summary>
        private sealed class SucceedExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new SucceedTriggerPlanExecutable(Branch(Children(context, dto)), Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 装配显式失败的结果包装节点及诊断原因。
        /// </summary>
        private sealed class FailExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                return new FailTriggerPlanExecutable(Branch(Children(context, dto)), dto.Reason, Condition(context, dto), dto.Weight);
            }
        }

        /// <summary>
        /// 将描述的元数据作为子节点的包装信息，不解释业务机制。
        /// </summary>
        private sealed class MetadataExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                var metadataKind = ParseMetadataKind(dto);
                return new MetadataTriggerPlanExecutable(
                    Branch(Children(context, dto)),
                    metadataKind,
                    dto.Values,
                    Condition(context, dto),
                    dto.Weight);
            }

            private static ETriggerPlanMetadataKind ParseMetadataKind(TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                var value = !string.IsNullOrWhiteSpace(dto.MetadataKind) ? dto.MetadataKind : dto.Kind;
                if (string.IsNullOrWhiteSpace(value))
                {
                    return ETriggerPlanMetadataKind.Generic;
                }

                switch (value.Trim().ToLowerInvariant())
                {
                    case "tag":
                    case "tags":
                        return ETriggerPlanMetadataKind.Tags;
                    case "modifier":
                    case "modifiers":
                        return ETriggerPlanMetadataKind.Modifiers;
                    case "stack":
                        return ETriggerPlanMetadataKind.Stack;
                    case "hierarchy":
                        return ETriggerPlanMetadataKind.Hierarchy;
                    case "capability":
                        return ETriggerPlanMetadataKind.Capability;
                    case "duration":
                        return ETriggerPlanMetadataKind.Duration;
                    case "continuous":
                        return ETriggerPlanMetadataKind.Continuous;
                }

                return Enum.TryParse<ETriggerPlanMetadataKind>(value, true, out var kind)
                    ? kind
                    : ETriggerPlanMetadataKind.Generic;
            }
        }

        /// <summary>
        /// 从配置装配调度包装节点；不在转换时登记运行任务。
        /// </summary>
        private sealed class ScheduledExecutionNodeConverter : ExecutionNodeConverterBase
        {
            public override ITriggerPlanExecutable Convert(
                TriggerPlanExecutionNodeConverter context,
                TriggerPlanJsonDatabase.ExecutionNodeDto dto)
            {
                var modeText = dto.ScheduleMode;
                if (string.IsNullOrWhiteSpace(modeText))
                    modeText = dto.Kind;
                if (!System.Enum.TryParse<EScheduleMode>(modeText, true, out var mode))
                    throw new InvalidOperationException($"Scheduled execution node mode not supported: {modeText}");

                return new ScheduledTriggerPlanExecutable(
                    Branch(Children(context, dto)),
                    mode,
                    dto.IntervalMs,
                    dto.MaxExecutions,
                    dto.CanBeInterrupted,
                    Condition(context, dto),
                    dto.Weight);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime.Config.Plans;

namespace AbilityKit.Triggering.Runtime.Plan.Json
{
    /// <summary>
    /// 提供运行时触发计划的 JSON 加载与装配；此部分负责在预算内保留和复制文档解析值，不缓存绑定后的执行对象。
    /// </summary>
    public sealed partial class TriggerPlanJsonDatabase
    {
        /// <summary>
        /// 文档私有的解析值模板。仅复制明确的值族，不保存世界对象、执行根或 Cue；
        /// 对外复制完整 DTO；内部只读转换只交付独立运行记录。集合、字符串及描述节点均计入有界逻辑预算。
        /// </summary>
        internal sealed class RuntimeParsedTemplate
        {
            internal const int MaxNodes = 32768, MaxDepth = 128, MaxBytes = 8 * 1024 * 1024;
            private readonly TriggerPlanDatabaseDto _value;
            internal long PayloadBytes { get; }

            private RuntimeParsedTemplate(TriggerPlanDatabaseDto value, long bytes)
            {
                _value = value;
                PayloadBytes = bytes;
            }

            internal static RuntimeParsedTemplate Capture(TriggerPlanDatabaseDto value, long byteLimit)
            {
                try
                {
                    var copy = new ValueCopier(Math.Min(byteLimit, MaxBytes));
                    var root = copy.Copy(value, 0);
                    return new RuntimeParsedTemplate(root, copy.Bytes);
                }
                catch (TemplateLimitException) { return null; }
            }

            internal TriggerPlanDatabaseDto CreateValue() => new ValueCopier(MaxBytes).Copy(_value, 0);

            /// <summary>
            /// 首次合库且没有模块实例时，仅在同步转换期间读取私有规则描述，不向外返回模板引用。
            /// 字符串索引、动作参数和执行树由读取器重建；直接进入存储的黑板声明必须深复制。
            /// 模块展开可能经序列化扩展点访问 DTO，仍使用完整副本。
            /// </summary>
            internal TriggerPlanRecordStore<Record> Read(Func<TriggerCueDescriptor, ITriggerCue> createCue,
                DocumentLoadMeasurement timing, bool firstMerge)
            {
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var dto = firstMerge && !(_value.ModuleInstances?.Count > 0) && !(_value.TemplateInstances?.Count > 0)
                    ? new TriggerPlanDatabaseDto
                    {
                        FormatVersion = _value.FormatVersion,
                        Triggers = _value.Triggers,
                        Behaviors = _value.Behaviors,
                        Nodes = _value.Nodes,
                        Strings = _value.Strings,
                        Blackboards = new ValueCopier(MaxBytes).CopyBlackboards(_value.Blackboards, 1)
                    }
                    : CreateValue();
                timing.Copy = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                timing.TemplateHit = true;
                return TriggerPlanJsonReader.Read(dto, createCue, timing);
            }

            /// <summary>
            /// 复制超出深度、节点数或逻辑字节预算时使用的内部异常；捕获模板时将其转换为不保留模板。
            /// </summary>
            private sealed class TemplateLimitException : Exception { }

            /// <summary>
            /// 显式字段复制维护可变叶子的边界。新增 DTO 字段须补齐复制及字段覆盖合同，
            /// 运行时不通过反射、JSON 中转或可变对象共享猜测扩展值的复制语义。
            /// </summary>
            private sealed class ValueCopier
            {
                private readonly long _limit;
                private int _nodes;
                internal long Bytes { get; private set; }
                internal ValueCopier(long limit) => _limit = limit;

                private void Reserve(long bytes, int depth, int nodes = 1)
                {
                    if (depth > MaxDepth || nodes > MaxNodes - _nodes || bytes > _limit - Bytes)
                        throw new TemplateLimitException();
                    _nodes += nodes;
                    Bytes += bytes;
                }

                private string Text(string value)
                {
                    if (value != null) Reserve(24L + value.Length * 2L, 0);
                    return value;
                }

                private List<T> List<T>(List<T> source, int depth, Func<ValueCopier, T, int, T> copy)
                {
                    if (source == null) return null;
                    Reserve(24L + source.Count * 8L, depth, source.Count + 1);
                    var result = new List<T>(source.Count);
                    foreach (var item in source) result.Add(copy(this, item, depth + 1));
                    return result;
                }

                private Dictionary<string, T> Map<T>(Dictionary<string, T> source, int depth, Func<ValueCopier, T, int, T> copy)
                {
                    if (source == null) return null;
                    Reserve(48L + source.Count * 32L, depth, source.Count + 1);
                    var result = new Dictionary<string, T>(source.Count, source.Comparer);
                    foreach (var pair in source) result.Add(Text(pair.Key), copy(this, pair.Value, depth + 1));
                    return result;
                }

                private Dictionary<int, string> Strings(Dictionary<int, string> source, int depth)
                {
                    if (source == null) return null;
                    Reserve(48L + source.Count * 32L, depth, source.Count + 1);
                    var result = new Dictionary<int, string>(source.Count, source.Comparer);
                    foreach (var pair in source) result.Add(pair.Key, Text(pair.Value));
                    return result;
                }

                internal List<BlackboardInitializationPlan> CopyBlackboards(List<BlackboardInitializationPlan> source, int depth) =>
                    List(source, depth, static (copier, item, level) => copier.Copy(item, level));

                internal TriggerPlanDatabaseDto Copy(TriggerPlanDatabaseDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(96, depth);
                    return new TriggerPlanDatabaseDto
                    {
                        FormatVersion = value.FormatVersion,
                        Triggers = List(value.Triggers, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Templates = Map(value.Templates, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Modules = Map(value.Modules, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        ModuleInstances = List(value.ModuleInstances, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        TemplateInstances = List(value.TemplateInstances, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Behaviors = Map(value.Behaviors, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Nodes = Map(value.Nodes, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Strings = Strings(value.Strings, depth + 1),
                        Blackboards = CopyBlackboards(value.Blackboards, depth + 1),
                    };
                }

                internal TriggerPlanDto Copy(TriggerPlanDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(144, depth);
                    return new TriggerPlanDto
                    {
                        TriggerId = value.TriggerId,
                        EventName = Text(value.EventName),
                        EventId = value.EventId,
                        AllowExternal = value.AllowExternal,
                        Phase = value.Phase,
                        Priority = value.Priority,
                        Scope = value.Scope,
                        Template = Copy(value.Template, depth + 1),
                        Predicate = Copy(value.Predicate, depth + 1),
                        Actions = List(value.Actions, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        ExecutionControl = Copy(value.ExecutionControl, depth + 1),
                        ExecutionRoot = Copy(value.ExecutionRoot, depth + 1),
                        CueId = Text(value.CueId),
                        CuePrimaryAssetId = Text(value.CuePrimaryAssetId),
                        CueSecondaryAssetId = Text(value.CueSecondaryAssetId),
                        CuePayload = Text(value.CuePayload),
                    };
                }

                internal TriggerPlanModuleTemplateDto Copy(TriggerPlanModuleTemplateDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(96, depth);
                    return new TriggerPlanModuleTemplateDto
                    {
                        Id = Text(value.Id),
                        TemplateId = Text(value.TemplateId),
                        ModuleId = Text(value.ModuleId),
                        DisplayName = Text(value.DisplayName),
                        Description = Text(value.Description),
                        Parameters = List(value.Parameters, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Defaults = Map(value.Defaults, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Triggers = List(value.Triggers, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Behaviors = Map(value.Behaviors, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Nodes = Map(value.Nodes, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                    };
                }

                internal TriggerPlanModuleInstanceDto Copy(TriggerPlanModuleInstanceDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(88, depth);
                    return new TriggerPlanModuleInstanceDto
                    {
                        Id = Text(value.Id),
                        InstanceId = Text(value.InstanceId),
                        TemplateId = Text(value.TemplateId),
                        ModuleId = Text(value.ModuleId),
                        TriggerIdOffset = value.TriggerIdOffset,
                        TriggerIdBase = value.TriggerIdBase,
                        EventNamePrefix = Text(value.EventNamePrefix),
                        EventNameSuffix = Text(value.EventNameSuffix),
                        Bindings = Map(value.Bindings, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                    };
                }

                internal TemplateParameterDto Copy(TemplateParameterDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(56, depth);
                    return new TemplateParameterDto
                    {
                        Name = Text(value.Name),
                        Kind = Text(value.Kind),
                        Required = value.Required,
                        Description = Text(value.Description),
                        Default = Copy(value.Default, depth + 1),
                    };
                }

                internal TriggerTemplateBindingDto Copy(TriggerTemplateBindingDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(32, depth);
                    return new TriggerTemplateBindingDto
                    {
                        TemplateId = Text(value.TemplateId),
                        Bindings = Map(value.Bindings, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                    };
                }

                internal PredicatePlanDto Copy(PredicatePlanDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(32, depth);
                    return new PredicatePlanDto
                    {
                        Kind = Text(value.Kind),
                        Nodes = List(value.Nodes, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                    };
                }

                internal BoolExprNodeDto Copy(BoolExprNodeDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(72, depth);
                    return new BoolExprNodeDto
                    {
                        Kind = Text(value.Kind),
                        ConstValue = value.ConstValue,
                        CompareOp = Text(value.CompareOp),
                        Left = Copy(value.Left, depth + 1),
                        Right = Copy(value.Right, depth + 1),
                        FunctionId = value.FunctionId,
                        FunctionArity = value.FunctionArity,
                    };
                }

                internal ActionCallPlanDto Copy(ActionCallPlanDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(144, depth);
                    return new ActionCallPlanDto
                    {
                        ActionId = value.ActionId,
                        Arity = value.Arity,
                        Arg0 = Copy(value.Arg0, depth + 1),
                        Arg1 = Copy(value.Arg1, depth + 1),
                        Args = Map(value.Args, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        ScheduleMode = Text(value.ScheduleMode),
                        ScheduleParam = value.ScheduleParam,
                        MaxExecutions = value.MaxExecutions,
                        CanBeInterrupted = value.CanBeInterrupted,
                        ExecutionPolicy = Text(value.ExecutionPolicy),
                        RetryMaxRetries = value.RetryMaxRetries,
                        RetryDelayMs = value.RetryDelayMs,
                        CueId = Text(value.CueId),
                        CuePrimaryAssetId = Text(value.CuePrimaryAssetId),
                        CueSecondaryAssetId = Text(value.CueSecondaryAssetId),
                        CuePayload = Text(value.CuePayload),
                    };
                }

                internal ExecutionControlPlanDto Copy(ExecutionControlPlanDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(40, depth);
                    return new ExecutionControlPlanDto
                    {
                        Mode = Text(value.Mode),
                        MaxExecutions = value.MaxExecutions,
                        CooldownMs = value.CooldownMs,
                    };
                }

                internal ExecutionNodeDto Copy(ExecutionNodeDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(224, depth);
                    return new ExecutionNodeDto
                    {
                        Kind = Text(value.Kind),
                        BehaviorRef = Text(value.BehaviorRef),
                        BehaviorId = Text(value.BehaviorId),
                        NodeRef = Text(value.NodeRef),
                        NodeId = Text(value.NodeId),
                        Ref = Text(value.Ref),
                        Action = Copy(value.Action, depth + 1),
                        Condition = Copy(value.Condition, depth + 1),
                        UntilCondition = Copy(value.UntilCondition, depth + 1),
                        Collection = Copy(value.Collection, depth + 1),
                        ItemTarget = Copy(value.ItemTarget, depth + 1),
                        Children = List(value.Children, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        ElseChildren = List(value.ElseChildren, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                        Count = value.Count,
                        MaxIterations = value.MaxIterations,
                        Weight = value.Weight,
                        Reason = Text(value.Reason),
                        ScheduleMode = Text(value.ScheduleMode),
                        IntervalMs = value.IntervalMs,
                        MaxExecutions = value.MaxExecutions,
                        CanBeInterrupted = value.CanBeInterrupted,
                        MetadataKind = Text(value.MetadataKind),
                        Values = Map(value.Values, depth + 1, static (copier, text, _) => copier.Text(text)),
                        SourceKind = Text(value.SourceKind),
                        SourceId = Text(value.SourceId),
                        SourcePath = Text(value.SourcePath),
                    };
                }

                internal NumericValueRefDto Copy(NumericValueRefDto value, int depth)
                {
                    if (value == null) return null;
                    Reserve(200, depth);
                    return new NumericValueRefDto
                    {
                        Kind = Text(value.Kind),
                        ConstValue = value.ConstValue,
                        BoardId = value.BoardId,
                        KeyId = value.KeyId,
                        FieldId = value.FieldId,
                        DomainId = Text(value.DomainId),
                        Key = Text(value.Key),
                        ExprText = Text(value.ExprText),
                        Required = value.Required,
                        HasFallback = value.HasFallback,
                        FallbackValue = value.FallbackValue,
                        HasMin = value.HasMin,
                        MinValue = value.MinValue,
                        HasMax = value.HasMax,
                        MaxValue = value.MaxValue,
                        HasScale = value.HasScale,
                        Scale = value.Scale,
                        Offset = value.Offset,
                        Label = Text(value.Label),
                        Scope = Text(value.Scope),
                        KeyType = value.KeyType,
                        BoolValue = value.BoolValue,
                        StringValue = Text(value.StringValue),
                    };
                }

                internal BlackboardInitializationPlan Copy(BlackboardInitializationPlan value, int depth)
                {
                    if (value == null) return null;
                    Reserve(56, depth);
                    return new BlackboardInitializationPlan
                    {
                        BoardId = value.BoardId,
                        Name = Text(value.Name),
                        Scope = Text(value.Scope),
                        OwnerId = Text(value.OwnerId),
                        Keys = List(value.Keys, depth + 1, static (copier, item, level) => copier.Copy(item, level)),
                    };
                }

                internal BlackboardInitializationKey Copy(BlackboardInitializationKey value, int depth)
                {
                    if (value == null) return null;
                    Reserve(96, depth);
                    return new BlackboardInitializationKey
                    {
                        KeyId = value.KeyId,
                        Name = Text(value.Name),
                        Type = value.Type,
                        IntValue = value.IntValue,
                        BoolValue = value.BoolValue,
                        FloatValue = value.FloatValue,
                        DoubleValue = value.DoubleValue,
                        StringValue = Text(value.StringValue),
                        CanRead = value.CanRead,
                        CanWrite = value.CanWrite,
                    };
                }
            }
        }
    }
}

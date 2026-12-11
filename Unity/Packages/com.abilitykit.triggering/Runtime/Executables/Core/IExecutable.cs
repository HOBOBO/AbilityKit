using System;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Context;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 区分兼容执行器的成功、跳过、失败和中断，不与正式计划结果混用。
    /// </summary>
    public enum EExecutionStatus : byte
    {
        /// <summary>
        /// 正常执行完毕，可报告零计数。
        /// </summary>
        Success = 0,
        /// <summary>
        /// 没有进入当前分支，不等同于失败。
        /// </summary>
        Skipped = 1,
        /// <summary>
        /// 执行报告错误，已发生的副作用不撤销。
        /// </summary>
        Failed = 2,
        /// <summary>
        /// 执行被中断，组合节点可以据此终止遍历。
        /// </summary>
        Interrupted = 3
    }

    /// <summary>
    /// 汇报兼容节点的执行状态与计数，不携带执行上下文或恢复数据。
    /// </summary>
    public readonly struct ExecutionResult
    {
        /// <summary>
        /// 此结果表示的执行状态。
        /// </summary>
        public readonly EExecutionStatus Status;
        /// <summary>
        /// 返回的已执行计数；不能当作宿主调度进度。
        /// </summary>
        public readonly int ExecutedCount;
        /// <summary>
        /// 非成功结果可附带的诊断原因。
        /// </summary>
        public readonly string FailureReason;

        /// <summary>
        /// 检查结果是否属于成功状态。
        /// </summary>
        public bool IsSuccess => Status == EExecutionStatus.Success;
        /// <summary>
        /// 检查当前分支是否被跳过。
        /// </summary>
        public bool IsSkipped => Status == EExecutionStatus.Skipped;
        /// <summary>
        /// 检查结果是否属于失败状态。
        /// </summary>
        public bool IsFailed => Status == EExecutionStatus.Failed;
        /// <summary>
        /// 检查是否报告执行中断。
        /// </summary>
        public bool IsInterrupted => Status == EExecutionStatus.Interrupted;

        /// <summary>
        /// 创建附带执行计数的正常结果。
        /// </summary>
        public static ExecutionResult Success(int executedCount = 1)
            => new(EExecutionStatus.Success, executedCount, null);

        /// <summary>
        /// 创建可附带原因的零计数跳过结果。
        /// </summary>
        public static ExecutionResult Skipped(string reason = null)
            => new(EExecutionStatus.Skipped, 0, reason);

        /// <summary>
        /// 创建附带原因的失败结果，不回滚副作用。
        /// </summary>
        public static ExecutionResult Failed(string reason)
            => new(EExecutionStatus.Failed, 0, reason);

        /// <summary>
        /// 创建供组合节点识别的中断结果。
        /// </summary>
        public static ExecutionResult Interrupted(string reason)
            => new(EExecutionStatus.Interrupted, 0, reason);

        /// <summary>
        /// 用于组合汇总起点的零计数成功结果。
        /// </summary>
        public static ExecutionResult None => new(EExecutionStatus.Success, 0, null);

        private ExecutionResult(EExecutionStatus status, int executedCount, string failureReason)
        {
            Status = status;
            ExecutedCount = executedCount;
            FailureReason = failureReason;
        }

        /// <summary>
        /// 按状态汇总两个兼容执行结果；成功结果的执行数可以累加。
        /// </summary>
        public ExecutionResult Merge(ExecutionResult other)
        {
            if (other.IsFailed || other.IsInterrupted) return other;
            if (IsFailed || IsInterrupted) return this;
            if (other.IsSkipped) return this;
            if (IsSkipped) return other;
            return new ExecutionResult(EExecutionStatus.Success, ExecutedCount + other.ExecutedCount, null);
        }
    }

    /// <summary>
    /// 描述兼容节点类型与默认调度信息，不保存实例执行状态。
    /// </summary>
    public readonly struct ExecutableMetadata
    {
        /// <summary>
        /// 用于标识兼容节点类别的数字值。
        /// </summary>
        public readonly int TypeId;
        /// <summary>
        /// 用于配置与诊断的节点类别名称。
        /// </summary>
        public readonly string TypeName;
        /// <summary>
        /// 标明此类型可包含子节点，不表示当前已有子节点。
        /// </summary>
        public readonly bool IsComposite;
        /// <summary>
        /// 标明此类型携带调度描述，不表示当前已登记。
        /// </summary>
        public readonly bool IsScheduled;
        /// <summary>
        /// 元数据建议的时长参数，单位为毫秒。
        /// </summary>
        public readonly float? DefaultDurationMs;
        /// <summary>
        /// 元数据建议的周期参数，单位为毫秒。
        /// </summary>
        public readonly float? DefaultPeriodMs;

        /// <summary>
        /// 保存节点类型、特征标志和默认时间参数。
        /// </summary>
        public ExecutableMetadata(
            int typeId,
            string typeName,
            bool isComposite = false,
            bool isScheduled = false,
            float? defaultDurationMs = null,
            float? defaultPeriodMs = null)
        {
            TypeId = typeId;
            TypeName = typeName;
            IsComposite = isComposite;
            IsScheduled = isScheduled;
            DefaultDurationMs = defaultDurationMs;
            DefaultPeriodMs = defaultPeriodMs;
        }
    }

    /// <summary>
    /// 旧配置组装体系使用的共同节点描述接口；正式计划执行使用 ITriggerPlanExecutable。
    /// </summary>
    public interface IExecutable
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        string Name { get; }
        /// <summary>
        /// 供转换和识别使用的节点分类与调度元数据。
        /// </summary>
        ExecutableMetadata Metadata { get; }
        /// <summary>
        /// 使用当前动作上下文运行节点并返回兼容结果。
        /// </summary>
        ExecutionResult Execute(ActionContext ctx);
    }

    /// <summary>
    /// 标记不提供子节点枚举的兼容执行叶子。
    /// </summary>
    public interface IAtomicExecutable : IExecutable
    {
    }

    /// <summary>
    /// 公开按索引访问子节点的兼容组合契约。
    /// </summary>
    public interface ICompositeExecutable : IExecutable
    {
        /// <summary>
        /// 可按索引访问的子节点数量。
        /// </summary>
        int ChildCount { get; }
        /// <summary>
        /// 读取指定索引的子节点；无对应节点时由实现报告。
        /// </summary>
        ISimpleExecutable GetChild(int index);
    }

    /// <summary>
    /// 标记可在动作上下文中直接调用的兼容节点。
    /// </summary>
    public interface ISimpleExecutable : IExecutable
    {
    }

    /// <summary>
    /// 标记按序遍历子节点的兼容节点类别。
    /// </summary>
    public interface ISequenceExecutable : ICompositeExecutable
    {
    }

    /// <summary>
    /// 标记可尝试多个候选分支的兼容节点类别。
    /// </summary>
    public interface ISelectorExecutable : ICompositeExecutable
    {
    }

    /// <summary>
    /// 标记带并列子节点汇总策略的兼容节点，不承诺实际并行。
    /// </summary>
    public interface IParallelExecutable : ICompositeExecutable
    {
        /// <summary>
        /// 组合节点对子结果的遍历与终止策略。
        /// </summary>
        ECompositeMode ParallelMode { get; set; }
    }

    /// <summary>
    /// 表示两个数值间的兼容比较关系。
    /// </summary>
    public enum ECompareMode
    {
        /// <summary>
        /// 比较左值是否等于右值。
        /// </summary>
        Equal,
        /// <summary>
        /// 比较左值是否不等于右值。
        /// </summary>
        NotEqual,
        /// <summary>
        /// 比较左值是否严格大于右值。
        /// </summary>
        Greater,
        /// <summary>
        /// 比较左值是否大于或等于右值。
        /// </summary>
        GreaterOrEqual,
        /// <summary>
        /// 比较左值是否严格小于右值。
        /// </summary>
        Less,
        /// <summary>
        /// 比较左值是否小于或等于右值。
        /// </summary>
        LessOrEqual
    }

    /// <summary>
    /// 提供兼容条件的通过状态和可选拒绝原因。
    /// </summary>
    public readonly struct ConditionResult
    {
        /// <summary>
        /// 表示允许进入受保护的节点。
        /// </summary>
        public bool Passed { get; }
        /// <summary>
        /// 未通过条件时可供诊断的原因。
        /// </summary>
        public string FailureReason { get; }

        /// <summary>
        /// 返回通过且没有失败原因的条件结果。
        /// </summary>
        public static ConditionResult Pass => new(true, null);
        /// <summary>
        /// 用可选原因构造不通过结果。
        /// </summary>
        public static ConditionResult Fail(string reason = null) => new(false, reason);

        private ConditionResult(bool passed, string failureReason)
        {
            Passed = passed;
            FailureReason = failureReason;
        }
    }

    /// <summary>
    /// 在动作上下文中求值的旧式条件契约，不运行动作。
    /// </summary>
    public interface ICondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        string Name { get; }
        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        ConditionResult Evaluate(ActionContext ctx);
    }

    /// <summary>
    /// 允许兼容转换器把条件配置交给实现初始化。
    /// </summary>
    public interface IConfigurableCondition : ICondition
    {
        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        void Configure(ConditionConfig config, ConfigToExecutableConverter converter);
    }

    /// <summary>
    /// 在执行时解析两个数值引用并按配置进行比较。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.NumericCompare, "NumericCompare")]
    public sealed class NumericCompareCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "NumericCompare";
        /// <summary>
        /// 比较前需解析的左侧引用。
        /// </summary>
        public NumericValueRef Left { get; set; }
        /// <summary>
        /// 比较前需解析的右侧引用。
        /// </summary>
        public NumericValueRef Right { get; set; }
        /// <summary>
        /// 实例求值时采用的数值比较方式。
        /// </summary>
        public ECompareMode Mode { get; set; } = ECompareMode.Equal;

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
            Left = converter.ConvertNumericValueRef(config.Left);
            Right = converter.ConvertNumericValueRef(config.Right);
            Mode = ParseCompareMode(config.CompareOp);
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            var left = Left.Resolve(ctx);
            var right = Right.Resolve(ctx);
            var passed = Mode switch
            {
                ECompareMode.Equal => Math.Abs(left - right) < 0.0001d,
                ECompareMode.NotEqual => Math.Abs(left - right) >= 0.0001d,
                ECompareMode.Greater => left > right,
                ECompareMode.GreaterOrEqual => left >= right,
                ECompareMode.Less => left < right,
                ECompareMode.LessOrEqual => left <= right,
                _ => false
            };

            return passed ? ConditionResult.Pass : ConditionResult.Fail($"{left} {Mode} {right}");
        }

        private static ECompareMode ParseCompareMode(string compareOp)
        {
            return compareOp?.ToLowerInvariant() switch
            {
                "not_equal" or "notequal" or "neq" or "!=" => ECompareMode.NotEqual,
                "greater" or ">" => ECompareMode.Greater,
                "greater_or_equal" or "greaterequal" or ">=" => ECompareMode.GreaterOrEqual,
                "less" or "<" => ECompareMode.Less,
                "less_or_equal" or "lessequal" or "<=" => ECompareMode.LessOrEqual,
                _ => ECompareMode.Equal
            };
        }
    }

    /// <summary>
    /// 直接用载荷字段与常量比较，可反转比较关系。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.PayloadCompare, "PayloadCompare")]
    public sealed class PayloadCompareCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "PayloadCompare";
        /// <summary>
        /// 解析当前载荷时查询的字段标识。
        /// </summary>
        public int FieldId { get; set; }
        /// <summary>
        /// 实例求值时采用的数值比较方式。
        /// </summary>
        public ECompareMode Mode { get; set; } = ECompareMode.Equal;
        /// <summary>
        /// 作为比较右值的配置常量。
        /// </summary>
        public NumericValueRef CompareValue { get; set; }
        /// <summary>
        /// 是否反转比较得到的通过状态。
        /// </summary>
        public bool Negate { get; set; }

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
            FieldId = config.FieldId;
            CompareValue = converter.ConvertNumericValueRef(config.CompareValue);
            Negate = config.Negate;
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            return ConditionResult.Fail("PayloadCompare requires a formal payload predicate binding");
        }
    }

    /// <summary>
    /// 将多个条件组合为全部通过或任一通过。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.Multi, "Multi")]
    public sealed class MultiCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "Multi";
        /// <summary>
        ///  按配置顺序检查的子条件集合。
        /// </summary>
        public ICondition[] Conditions { get; set; } = Array.Empty<ICondition>();
        /// <summary>
        /// 为真时要求子条件全部通过，否则检查任一通过。
        /// </summary>
        public bool RequireAll { get; set; } = true;

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            if (Conditions == null || Conditions.Length == 0) return ConditionResult.Pass;

            ConditionResult lastFailure = ConditionResult.Pass;
            for (int i = 0; i < Conditions.Length; i++)
            {
                var result = Conditions[i]?.Evaluate(ctx) ?? ConditionResult.Fail($"Condition[{i}] is null");
                if (RequireAll && !result.Passed) return result;
                if (!RequireAll && result.Passed) return ConditionResult.Pass;
                lastFailure = result;
            }

            return RequireAll ? ConditionResult.Pass : lastFailure;
        }
    }

    /// <summary>
    /// 对内部条件的通过状态取反。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.Not, "Not")]
    public sealed class NotCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "Not";
        /// <summary>
        /// 访问包装的主体节点，不会执行它。
        /// </summary>
        public ICondition Inner { get; set; }

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            var result = Inner?.Evaluate(ctx) ?? ConditionResult.Fail("Inner condition is null");
            return result.Passed ? ConditionResult.Fail("Inner condition passed") : ConditionResult.Pass;
        }
    }

    /// <summary>
    /// 要求配置的子条件均通过。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.And, "And")]
    public sealed class AndCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "And";
        /// <summary>
        ///  按配置顺序检查的子条件集合。
        /// </summary>
        public ICondition[] Conditions { get; set; } = Array.Empty<ICondition>();

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            if (Conditions == null || Conditions.Length == 0) return ConditionResult.Pass;
            for (int i = 0; i < Conditions.Length; i++)
            {
                var result = Conditions[i]?.Evaluate(ctx) ?? ConditionResult.Fail($"Condition[{i}] is null");
                if (!result.Passed) return result;
            }

            return ConditionResult.Pass;
        }
    }

    /// <summary>
    /// 允许任一子条件通过。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.Or, "Or")]
    public sealed class OrCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "Or";
        /// <summary>
        ///  按配置顺序检查的子条件集合。
        /// </summary>
        public ICondition[] Conditions { get; set; } = Array.Empty<ICondition>();

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            if (Conditions == null || Conditions.Length == 0) return ConditionResult.Fail("No conditions");
            ConditionResult lastFailure = ConditionResult.Fail("No condition passed");
            for (int i = 0; i < Conditions.Length; i++)
            {
                var result = Conditions[i]?.Evaluate(ctx) ?? ConditionResult.Fail($"Condition[{i}] is null");
                if (result.Passed) return ConditionResult.Pass;
                lastFailure = result;
            }

            return lastFailure;
        }
    }

    /// <summary>
    /// 不读取上下文，返回配置的常量布尔结果。
    /// </summary>
    [ConditionTypeId(TypeIdRegistry.Condition.Const, "Const")]
    public sealed class ConstCondition : IConfigurableCondition
    {
        /// <summary>
        /// 供转换器及诊断读取的节点或条件名称。
        /// </summary>
        public string Name => "Const";
        /// <summary>
        /// 不依赖上下文的固定布尔结果。
        /// </summary>
        public bool Value { get; set; } = true;

        /// <summary>
        /// 读取兼容配置字段并装配该条件的求值参数。
        /// </summary>
        public void Configure(ConditionConfig config, ConfigToExecutableConverter converter)
        {
            Value = !config.Negate;
        }

        /// <summary>
        /// 以给定动作上下文求条件值，不执行条件后面的节点。
        /// </summary>
        public ConditionResult Evaluate(ActionContext ctx)
        {
            return Value ? ConditionResult.Pass : ConditionResult.Fail("Const condition evaluated to false");
        }
    }

    /// <summary>
    /// 暴露条件分支选择结果的兼容节点接口。
    /// </summary>
    public interface IConditionalExecutable : ICompositeExecutable
    {
        /// <summary>
        /// 根据当前上下文计算用于选择主体的条件索引。
        /// </summary>
        int EvaluateConditionIndex(ActionContext ctx);
    }

    /// <summary>
    /// 提供分支选择回调的旧式多路节点契约。
    /// </summary>
    public interface ISwitchExecutable : ICompositeExecutable
    {
        /// <summary>
        /// 由节点读取的当前分支选择函数。
        /// </summary>
        Func<object, int> ValueSelector { get; set; }
    }

    /// <summary>
    /// 标记以一个内部节点为主体的兼容包装对象。
    /// </summary>
    public interface IHasInner
    {
        /// <summary>
        /// 访问包装的主体节点，不会执行它。
        /// </summary>
        ISimpleExecutable Inner { get; set; }
    }

    /// <summary>
    /// 为外部调度提供兼容时间参数的可执行对象，不等于已登记任务。
    /// </summary>
    public interface IScheduledExecutable : IExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 声明外部调度应采用的推进模式。
        /// </summary>
        EScheduleMode ScheduleMode { get; }
        /// <summary>
        /// 标明是否提供周期推进语义。
        /// </summary>
        bool IsPeriodic { get; }
        /// <summary>
        /// 声明的周期长度，单位为毫秒。
        /// </summary>
        float PeriodMs { get; }
        /// <summary>
        /// 声明的延迟或持续时长，单位为毫秒。
        /// </summary>
        float DurationMs { get; }
    }
}

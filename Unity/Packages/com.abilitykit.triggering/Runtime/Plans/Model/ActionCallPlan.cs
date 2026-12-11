using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Config.Cue;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 保存动作参数元数和表达式引用，保持执行期求值与绑定分离。
    /// </summary>
    public readonly struct ActionArgumentsPlan
    {
        /// <summary>
        /// 动作的位置参数元数，也是选择委托类型的输入。
        /// </summary>
        public readonly byte Arity;
        /// <summary>
        /// 位置参数的第一项引用，在动作调用前求值。
        /// </summary>
        public readonly NumericValueRef Arg0;
        /// <summary>
        /// 位置参数的第二项引用，仅在签名需要时读取。
        /// </summary>
        public readonly NumericValueRef Arg1;
        /// <summary>
        /// 配置的具名参数引用；参数解析可以保留写入目标而非把它解引用。
        /// </summary>
        public readonly Dictionary<string, ActionArgValue> NamedArgs;

        /// <summary>
        /// 判断动作是否携带具名参数映射。
        /// </summary>
        public bool HasNamedArgs => NamedArgs != null && NamedArgs.Count > 0;

        /// <summary>
        /// 保存元数和参数引用；构造不解析实参。
        /// </summary>
        public ActionArgumentsPlan(byte arity, NumericValueRef arg0, NumericValueRef arg1, Dictionary<string, ActionArgValue> namedArgs)
        {
            Arity = arity;
            Arg0 = arg0;
            Arg1 = arg1;
            NamedArgs = namedArgs;
        }
    }

    /// <summary>
    /// 描述扁平动作的调度模式及参数；不持有调度条目或进度。
    /// </summary>
    public readonly struct ActionSchedulePlan
    {
        /// <summary>
        /// 决定动作即时运行还是委托宿主登记。
        /// </summary>
        public readonly Config.EActionScheduleMode Mode;
        /// <summary>
        /// 由所选调度模式解释的时间参数。
        /// </summary>
        public readonly float Param;
        /// <summary>
        /// 传给调度实现的次数上限。
        /// </summary>
        public readonly int MaxExecutions;
        /// <summary>
        /// 传给调度实现的常规中断许可。
        /// </summary>
        public readonly bool CanBeInterrupted;

        /// <summary>
        /// 保存动作的调度参数，不登记条目。
        /// </summary>
        public ActionSchedulePlan(Config.EActionScheduleMode mode, float param, int maxExecutions, bool canBeInterrupted)
        {
            Mode = mode;
            Param = param;
            MaxExecutions = maxExecutions;
            CanBeInterrupted = canBeInterrupted;
        }
    }

    /// <summary>
    /// 保存动作执行策略及重试参数；实际处理由执行或调度实现负责。
    /// </summary>
    public readonly struct ActionExecutionPlan
    {
        /// <summary>
        /// 配置动作的执行处理策略。
        /// </summary>
        public readonly Config.EActionExecutionPolicy Policy;
        /// <summary>
        /// 重试策略允许的额外重试次数。
        /// </summary>
        public readonly int RetryMaxRetries;
        /// <summary>
        /// 重试间隔，单位为毫秒。
        /// </summary>
        public readonly float RetryDelayMs;

        /// <summary>
        /// 保存策略与可选重试参数，不启动动作。
        /// </summary>
        public ActionExecutionPlan(Config.EActionExecutionPolicy policy, int retryMaxRetries = 3, float retryDelayMs = 0f)
        {
            Policy = policy;
            RetryMaxRetries = retryMaxRetries;
            RetryDelayMs = retryDelayMs;
        }
    }

    /// <summary>
    /// Action 调用计划（参数化动作描述）
    /// </summary>
    public readonly struct ActionCallPlan
    {
        /// <summary>
        /// 查找动作委托使用的动作标识。
        /// </summary>
        public readonly ActionId Id;
        /// <summary>
        /// 动作的位置参数元数，也是选择委托类型的输入。
        /// </summary>
        public readonly byte Arity;
        /// <summary>
        /// 位置参数的第一项引用，在动作调用前求值。
        /// </summary>
        public readonly NumericValueRef Arg0;
        /// <summary>
        /// 位置参数的第二项引用，仅在签名需要时读取。
        /// </summary>
        public readonly NumericValueRef Arg1;

        /// <summary>
        /// 具名参数字典（key=参数名，value=参数值引用）
        /// 为 null 时表示向后兼容的位置参数模式（使用 Arg0/Arg1）
        /// </summary>
        public readonly Dictionary<string, ActionArgValue> Args;

        /// <summary>
        /// 调度模式（Action 自身如何运行）
        /// Immediate: 立即执行一次
        /// Delayed: 延迟执行（等待 ScheduleParam 毫秒）
        /// Periodic: 周期执行（每 ScheduleParam 毫秒）
        /// Continuous: 持续调度执行（按 ScheduleParam 间隔，直到外部中断或达到执行次数）
        /// Timeline: 时间线执行（按时间轴序列）
        /// </summary>
        public readonly Config.EActionScheduleMode ScheduleMode;

        /// <summary>
        /// 调度参数
        /// Delayed: 延迟时间（毫秒）
        /// Periodic: 周期间隔（毫秒）
        /// Timeline: 时间线总时长（毫秒）
        /// </summary>
        public readonly float ScheduleParam;

        /// <summary>
        /// 最大执行次数（-1=无限，仅对 Periodic/Delayed 有效）
        /// </summary>
        public readonly int MaxExecutions;

        /// <summary>
        /// 是否可被中断（持续行为有效）
        /// </summary>
        public readonly bool CanBeInterrupted;

        /// <summary>
        /// 执行策略（单次执行的约束）
        /// </summary>
        public readonly Config.EActionExecutionPolicy ExecutionPolicy;

        /// <summary>
        /// WithRetry 策略的最大重试次数。
        /// </summary>
        public readonly int RetryMaxRetries;

        /// <summary>
        /// WithRetry 策略的单次重试延迟（毫秒）。0 表示同帧立即重试。
        /// </summary>
        public readonly float RetryDelayMs;

        /// <summary>
        /// 行为级 Cue 描述。为空时该 Action 不产生行为级 cue。
        /// </summary>
        public readonly TriggerCueDescriptor Cue;

        /// <summary>
        /// 创建无参数的动作调用（默认 Immediate）
        /// </summary>
        public ActionCallPlan(ActionId id)
        {
            Id = id;
            Arity = 0;
            Arg0 = default;
            Arg1 = default;
            Args = null;
            ScheduleMode = Config.EActionScheduleMode.Immediate;
            ScheduleParam = 0;
            MaxExecutions = -1;
            CanBeInterrupted = true;
            ExecutionPolicy = Config.EActionExecutionPolicy.Immediate;
            RetryMaxRetries = 3;
            RetryDelayMs = 0f;
            Cue = TriggerCueDescriptor.Empty;
        }

        /// <summary>
        /// 创建带参数的动作调用（默认 Immediate）
        /// </summary>
        public ActionCallPlan(ActionId id, NumericValueRef arg0, NumericValueRef arg1 = default, NumericValueRef arg2 = default)
        {
            Id = id;
            if (arg2.Kind != ENumericValueRefKind.Const || arg2.ConstValue != 0 || !string.IsNullOrEmpty(arg2.Key) || !string.IsNullOrEmpty(arg2.ExprText))
            {
                Arity = 3;
                Arg0 = arg0;
                Arg1 = arg1;
                Args = new Dictionary<string, ActionArgValue> { ["_2"] = ActionArgValue.Of(arg2, "_2") };
            }
            else if (arg1.Kind != ENumericValueRefKind.Const || arg1.ConstValue != 0 || !string.IsNullOrEmpty(arg1.Key) || !string.IsNullOrEmpty(arg1.ExprText))
            {
                Arity = 2;
                Arg0 = arg0;
                Arg1 = arg1;
                Args = null;
            }
            else if (arg0.Kind != ENumericValueRefKind.Const || arg0.ConstValue != 0 || !string.IsNullOrEmpty(arg0.Key) || !string.IsNullOrEmpty(arg0.ExprText))
            {
                Arity = 1;
                Arg0 = arg0;
                Arg1 = default;
                Args = null;
            }
            else
            {
                Arity = 0;
                Arg0 = default;
                Arg1 = default;
                Args = null;
            }
            ScheduleMode = Config.EActionScheduleMode.Immediate;
            ScheduleParam = 0;
            MaxExecutions = -1;
            CanBeInterrupted = true;
            ExecutionPolicy = Config.EActionExecutionPolicy.Immediate;
            RetryMaxRetries = 3;
            RetryDelayMs = 0f;
            Cue = TriggerCueDescriptor.Empty;
        }

        /// <summary>
        /// 创建带常量参数的动作调用（默认 Immediate）
        /// </summary>
        public ActionCallPlan(ActionId id, params double[] constArgs)
        {
            Id = id;
            switch (constArgs.Length)
            {
                case 0:
                    Arity = 0;
                    Arg0 = default;
                    Arg1 = default;
                    Args = null;
                    break;
                case 1:
                    Arity = 1;
                    Arg0 = NumericValueRef.Const(constArgs[0]);
                    Arg1 = default;
                    Args = null;
                    break;
                case 2:
                    Arity = 2;
                    Arg0 = NumericValueRef.Const(constArgs[0]);
                    Arg1 = NumericValueRef.Const(constArgs[1]);
                    Args = null;
                    break;
                default:
                    Arity = (byte)constArgs.Length;
                    Arg0 = NumericValueRef.Const(constArgs[0]);
                    Arg1 = NumericValueRef.Const(constArgs[1]);
                    Args = new Dictionary<string, ActionArgValue>();
                    for (int i = 2; i < constArgs.Length; i++)
                        Args[$"__{i}"] = ActionArgValue.OfConst(constArgs[i], $"__{i}");
                    break;
            }
            ScheduleMode = Config.EActionScheduleMode.Immediate;
            ScheduleParam = 0;
            MaxExecutions = -1;
            CanBeInterrupted = true;
            ExecutionPolicy = Config.EActionExecutionPolicy.Immediate;
            RetryMaxRetries = 3;
            RetryDelayMs = 0f;
            Cue = TriggerCueDescriptor.Empty;
        }

        /// <summary>
        /// 创建带有具名参数的 ActionCallPlan（默认 Immediate）
        /// </summary>
        public static ActionCallPlan WithArgs(ActionId id, Dictionary<string, ActionArgValue> args)
        {
            return new ActionCallPlan(id, args);
        }

        private ActionCallPlan(ActionId id, Dictionary<string, ActionArgValue> args)
        {
            Id = id;
            Arity = (byte)(args != null ? args.Count : 0);
            Arg0 = default;
            Arg1 = default;
            Args = args;
            ScheduleMode = Config.EActionScheduleMode.Immediate;
            ScheduleParam = 0;
            MaxExecutions = -1;
            CanBeInterrupted = true;
            ExecutionPolicy = Config.EActionExecutionPolicy.Immediate;
            RetryMaxRetries = 3;
            RetryDelayMs = 0f;
            Cue = TriggerCueDescriptor.Empty;
        }

        /// <summary>
        /// 是否使用了具名参数模式
        /// </summary>
        public bool HasNamedArgs => Arguments.HasNamedArgs;

        /// <summary>
        /// 描述动作元数、位置参数和具名参数的值。
        /// </summary>
        public ActionArgumentsPlan Arguments => new ActionArgumentsPlan(Arity, Arg0, Arg1, Args);

        /// <summary>
        /// 动作执行时间与登记方式的配置，不是调度状态。
        /// </summary>
        public ActionSchedulePlan Schedule => new ActionSchedulePlan(ScheduleMode, ScheduleParam, MaxExecutions, CanBeInterrupted);

        /// <summary>
        /// 描述动作失败或重试策略的配置，不是执行结果。
        /// </summary>
        public ActionExecutionPlan Execution => new ActionExecutionPlan(ExecutionPolicy, RetryMaxRetries, RetryDelayMs);

        /// <summary>
        /// 完整构造函数（用于扩展方法创建修改后的副本）
        /// </summary>
        public ActionCallPlan(
            ActionId id,
            byte arity,
            NumericValueRef arg0,
            NumericValueRef arg1,
            Dictionary<string, ActionArgValue> args,
            Config.EActionScheduleMode scheduleMode,
            float scheduleParam,
            int maxExecutions,
            bool canBeInterrupted,
            Config.EActionExecutionPolicy executionPolicy,
            int retryMaxRetries = 3,
            float retryDelayMs = 0f,
            in TriggerCueDescriptor cue = default)
        {
            if (retryMaxRetries < 0) throw new ArgumentOutOfRangeException(nameof(retryMaxRetries));
            if (retryDelayMs < 0f) throw new ArgumentOutOfRangeException(nameof(retryDelayMs));

            Id = id;
            Arity = arity;
            Arg0 = arg0;
            Arg1 = arg1;
            Args = args;
            ScheduleMode = scheduleMode;
            ScheduleParam = scheduleParam;
            MaxExecutions = maxExecutions;
            CanBeInterrupted = canBeInterrupted;
            ExecutionPolicy = executionPolicy;
            RetryMaxRetries = retryMaxRetries;
            RetryDelayMs = retryDelayMs;
            Cue = cue.IsEmpty ? TriggerCueDescriptor.Empty : cue;
        }
    }
}

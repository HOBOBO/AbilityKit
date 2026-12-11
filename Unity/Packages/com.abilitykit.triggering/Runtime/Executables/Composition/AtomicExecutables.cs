using System;
using AbilityKit.Core.Logging;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;
using AbilityKit.Triggering.Runtime.Context;
namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 空操作行为。
    /// </summary>
    public sealed class NoOpExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 共享的空操作节点，没有可变配置。
        /// </summary>
        public static readonly NoOpExecutable Instance = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "NoOp";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(0, "NoOp");

        /// <summary>
        /// 不执行动作，返回零计数成功。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
            => ExecutionResult.Success(0);
    }

    /// <summary>
    /// 失败行为
    /// </summary>
    public sealed class FailExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 共享的失败节点；修改原因会影响使用同一实例的调用者。
        /// </summary>
        public static readonly FailExecutable Instance = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Fail";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(1, "Fail");

        /// <summary>
        /// 节点返回失败时使用的可选诊断原因。
        /// </summary>
        public string Reason { get; set; }

        /// <summary>
        /// 返回带当前原因的失败结果，不执行动作。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
            => ExecutionResult.Failed(Reason ?? "Explicit failure");
    }

    /// <summary>
    /// 成功行为
    /// </summary>
    public sealed class SuccessExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 共享的显式成功节点。
        /// </summary>
        public static readonly SuccessExecutable Instance = new();

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Success";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(2, "Success");

        /// <summary>
        /// 直接返回成功，不调用动作委托。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
            => ExecutionResult.Success(0);
    }

    /// <summary>
    /// 旧式动作调用节点，持有在构造时绑定的委托和执行期数值参数；新计划使用动作调用叶子。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.ActionCall, "ActionCall")]
    public sealed class ActionCallExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "ActionCall";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.ActionCall, "ActionCall");

        /// <summary>
        /// 动作的诊断标识；执行时使用已绑定委托，不重新查表。
        /// </summary>
        public ActionId ActionId { get; set; }
        /// <summary>
        /// 第一个位置参数的求值描述。
        /// </summary>
        public NumericValueRef Arg0 { get; set; }
        /// <summary>
        /// 第二个位置参数的求值描述，仅双参数分支读取。
        /// </summary>
        public NumericValueRef Arg1 { get; set; }
        /// <summary>
        /// 绑定委托的位置参数个数，决定执行分支。
        /// </summary>
        public int Arity { get; set; }

        private readonly Action<ActionContext> _action0;
        private readonly Action<ActionContext, double> _action1;
        private readonly Action<ActionContext, double, double> _action2;

        /// <summary>
        /// 按重载绑定对应元数的动作，也可构造未绑定的配置对象；未绑定对象不能成功执行。
        /// </summary>
        public ActionCallExecutable(Action<ActionContext> action, ActionId actionId)
        {
            _action0 = action ?? throw new ArgumentNullException(nameof(action));
            ActionId = actionId;
            Arity = 0;
        }

        /// <summary>
        /// 按重载绑定对应元数的动作，也可构造未绑定的配置对象；未绑定对象不能成功执行。
        /// </summary>
        public ActionCallExecutable(Action<ActionContext, double> action, ActionId actionId, NumericValueRef arg0)
        {
            _action1 = action ?? throw new ArgumentNullException(nameof(action));
            ActionId = actionId;
            Arity = 1;
            Arg0 = arg0;
        }

        /// <summary>
        /// 按重载绑定对应元数的动作，也可构造未绑定的配置对象；未绑定对象不能成功执行。
        /// </summary>
        public ActionCallExecutable(Action<ActionContext, double, double> action, ActionId actionId, NumericValueRef arg0, NumericValueRef arg1)
        {
            _action2 = action ?? throw new ArgumentNullException(nameof(action));
            ActionId = actionId;
            Arity = 2;
            Arg0 = arg0;
            Arg1 = arg1;
        }

        /// <summary>
        /// 按重载绑定对应元数的动作，也可构造未绑定的配置对象；未绑定对象不能成功执行。
        /// </summary>
        public ActionCallExecutable() { }

        /// <summary>
        /// 以当前动作上下文解析参数并调用已绑定委托，异常转为失败诊断。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            try
            {
                var actionCtx = ctx ?? new ActionContext();

                ExecuteBound(actionCtx);
                return ExecutionResult.Success();
            }
            catch (Exception ex)
            {
                return ExecutionResult.Failed($"ActionCall[{ActionId}]: {ex.Message}");
            }
        }

        private void ExecuteBound(ActionContext ctx)
        {
            switch (Arity)
            {
                case 0 when _action0 != null:
                    _action0(ctx);
                    return;
                case 1 when _action1 != null:
                    _action1(ctx, Arg0.Resolve(ctx));
                    return;
                case 2 when _action2 != null:
                    _action2(ctx, Arg0.Resolve(ctx), Arg1.Resolve(ctx));
                    return;
                default:
                    throw new InvalidOperationException($"ActionCall[{ActionId}] is not bound. Create it through ActionDelegateFactory or a constructor with an action delegate.");
            }
        }
    }

    /// <summary>
    /// 旧式延迟描述叶子；执行仅记录请求时长，不阻塞线程或登记任务。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Delay, "Delay")]
    public sealed class DelayExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Delay";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Delay, "Delay");

        /// <summary>
        /// 配置的延迟毫秒数，调用时复制到结果字段。
        /// </summary>
        public float DelayMs { get; set; }
        /// <summary>
        /// 最近一次执行记录的延迟毫秒数，不是墙钟测量值。
        /// </summary>
        public float ActualDelayMs { get; private set; }

        /// <summary>
        /// 记录配置延迟并返回成功；不等待时间通过。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx) { ActualDelayMs = DelayMs; return ExecutionResult.Success(); }
    }

    /// <summary>
    /// 由外部增量推进的旧式等待状态，不是执行树调度器。
    /// </summary>
    public sealed class WaitExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Wait";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(201, "Wait");

        /// <summary>
        /// 判定等待完成的毫秒阈值。
        /// </summary>
        public float DurationMs { get; set; }
        private float _elapsed;

        /// <summary>
        /// 将累计等待时间清零并返回成功，调用本身不等待。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            _elapsed = 0f;
            return ExecutionResult.Success();
        }

        /// <summary>
        /// 将给定增量累加到已等待时间，单位为毫秒。
        /// </summary>
        public void Update(float deltaTimeMs)
        {
            _elapsed += deltaTimeMs;
        }

        /// <summary>
        /// 累计毫秒数达到配置时长时返回真。
        /// </summary>
        public bool IsCompleted => _elapsed >= DurationMs;
    }

    /// <summary>
    /// 兼容动作分发节点，按事件名的运行时哈希查找委托；不通过类型化事件总线。
    /// </summary>
    public sealed class EventSendExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "EventSend";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(300, "EventSend");

        /// <summary>
        /// 生成兼容查找键的事件名；不作为稳定跨进程 ID。
        /// </summary>
        public string EventName { get; set; }
        /// <summary>
        /// 供兼容查找使用的动作注册表。
        /// </summary>
        public ActionRegistry Events { get; set; }

        /// <summary>
        /// 查找并调用兼容事件委托；缺少绑定不失败，调用异常转为失败。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            try
            {
                int eventId = EventName?.GetHashCode() ?? 0;
                if (Events?.TryGet<Action<ActionContext>>(new ActionId(eventId), out var action, out _) == true)
                {
                    action(ctx);
                }
                return ExecutionResult.Success();
            }
            catch (Exception ex)
            {
                return ExecutionResult.Failed($"EventSend[{EventName}]: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 供旧式执行结构使用的调试日志叶子。
    /// </summary>
    public sealed class DebugLogExecutable : IAtomicExecutable, ISimpleExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "DebugLog";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(999, "DebugLog");

        /// <summary>
        /// 执行时可输出的诊断消息。
        /// </summary>
        public string Message { get; set; }
        /// <summary>
        /// 控制执行时是否输出诊断日志。
        /// </summary>
        public bool LogToConsole { get; set; } = true;

        /// <summary>
        /// 按日志开关输出消息并返回成功，不执行其他动作。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            if (LogToConsole)
            {
                Log.Info($"[Triggering] {Message}");
            }
            return ExecutionResult.Success();
        }
    }
}

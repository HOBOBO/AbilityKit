using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Variables.Numeric;
using AbilityKit.Triggering.Variables.Numeric.Expression;
using AbilityKit.Triggering.Collections;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 描述本次执行可用的宿主上下文、服务与控制。复制结构体不会克隆其引用字段，
    /// 尤其不会隔离取消、动作拒绝或执行计数等控制状态。
    /// </summary>
    public readonly struct ExecCtx<TCtx>
    {
        /// <summary>
        /// 由宿主提供的业务上下文；本结构不负责创建或释放它。
        /// </summary>
        public readonly TCtx Context;
        /// <summary>
        /// 供执行代码发布后续事件的总线；构造函数不替宿主提供默认实例。
        /// </summary>
        public readonly IEventBus EventBus;
        /// <summary>
        /// 供条件与函数引用查找委托的注册表。
        /// </summary>
        public readonly FunctionRegistry Functions;
        /// <summary>
        /// 供动作引用查找委托的注册表。
        /// </summary>
        public readonly ActionRegistry Actions;
        /// <summary>
        /// 将黑板引用解析到宿主提供的运行时实例。
        /// </summary>
        public readonly IBlackboardResolver Blackboards;
        /// <summary>
        /// 没有匹配的强类型访问器时使用的通用载荷访问入口。
        /// </summary>
        public readonly IPayloadAccessorRegistry Payloads;
        /// <summary>
        /// 供支持名称解析的运行路径查询稳定 ID 对应的名称。
        /// </summary>
        public readonly IIdNameRegistry IdNames;
        /// <summary>
        /// 以域标识分派数值变量的读取。
        /// </summary>
        public readonly INumericVarDomainRegistry NumericDomains;
        /// <summary>
        /// 供数值逆波兰表达式解析扩展函数。
        /// </summary>
        public readonly INumericRpnFunctionRegistry NumericFunctions;
        /// <summary>
        /// 供读取与求值路径采用的执行策略。
        /// </summary>
        public readonly ExecPolicy Policy;
        /// <summary>
        /// 本次执行的可变控制；可为空，复制上下文时保留同一引用。
        /// </summary>
        public readonly ExecutionControl Control;
        /// <summary>
        /// 可选的集合句柄解析器；遍历节点需要宿主提供该服务。
        /// </summary>
        public readonly ITriggerCollectionResolver Collections;
        /// <summary>
        /// 可选的宿主随机源；随机节点不使用隐式全局随机源。
        /// </summary>
        public readonly ITriggerRandomSource RandomSource;
        /// <summary>
        /// 可选的执行树调度入口；不处理扁平计划动作的调度。
        /// </summary>
        public readonly ITriggerExecutionScheduler ExecutionScheduler;

        /// <summary>
        /// 可选的强类型载荷访问器注册表；匹配的载荷类型优先通过它读取字段。
        /// </summary>
        public readonly IStronglyTypedPayloadAccessorRegistry StronglyTypedPayloads;

        /// <summary>
        /// 组装执行所需的引用，不装配强类型载荷访问器，也不取得服务所有权。
        /// </summary>
        public ExecCtx(TCtx context, IEventBus eventBus, FunctionRegistry functions, ActionRegistry actions, IBlackboardResolver blackboards, IPayloadAccessorRegistry payloads, IIdNameRegistry idNames, INumericVarDomainRegistry numericDomains, INumericRpnFunctionRegistry numericFunctions, ExecPolicy policy, ExecutionControl control, IFlatActionScheduler flatActionScheduler = null, ITriggerCollectionResolver collections = null, ITriggerRandomSource randomSource = null, ITriggerExecutionScheduler executionScheduler = null)
            : this(context, eventBus, functions, actions, blackboards, payloads, null, idNames, numericDomains,
                numericFunctions, policy, control, flatActionScheduler, collections, randomSource, executionScheduler)
        {
        }

        /// <summary>
        /// 组装执行所需的引用并指定强类型载荷访问器；未提供的服务保留为空。
        /// </summary>
        public ExecCtx(TCtx context, IEventBus eventBus, FunctionRegistry functions, ActionRegistry actions, IBlackboardResolver blackboards, IPayloadAccessorRegistry payloads, IStronglyTypedPayloadAccessorRegistry stronglyTypedPayloads, IIdNameRegistry idNames, INumericVarDomainRegistry numericDomains, INumericRpnFunctionRegistry numericFunctions, ExecPolicy policy, ExecutionControl control, IFlatActionScheduler flatActionScheduler = null, ITriggerCollectionResolver collections = null, ITriggerRandomSource randomSource = null, ITriggerExecutionScheduler executionScheduler = null)
        {
            Context = context;
            EventBus = eventBus;
            Functions = functions;
            Actions = actions;
            Blackboards = blackboards;
            Payloads = payloads;
            IdNames = idNames;
            NumericDomains = numericDomains;
            NumericFunctions = numericFunctions;
            Policy = policy;
            Control = control;
            StronglyTypedPayloads = stronglyTypedPayloads;
            FlatActionScheduler = flatActionScheduler;
            Collections = collections;
            RandomSource = randomSource;
            ExecutionScheduler = executionScheduler;
        }

        /// <summary>
        /// 可选的扁平动作登记入口；为 null 时只执行即时扁平动作。
        /// </summary>
        public readonly IFlatActionScheduler FlatActionScheduler;

        private ExecCtx(in ExecCtx<TCtx> source, TCtx context, IBlackboardResolver blackboards,
            ITriggerCollectionResolver collections)
        {
            this = source;
            Context = context;
            Blackboards = blackboards;
            Collections = collections;
        }

        /// <summary>
        /// 仅替换黑板解析器，其余执行服务与控制保持原值；传入 null 表示不提供黑板解析器。
        /// 不创建黑板、不转移所有权，也不隔离共享的执行控制状态。
        /// </summary>
        public ExecCtx<TCtx> WithBlackboards(IBlackboardResolver blackboards)
            => new ExecCtx<TCtx>(in this, Context, blackboards, Collections);

        /// <summary>
        /// 在同一次执行内替换业务上下文、黑板解析器和集合解析器，其余字段完整保留。
        /// 参数均为显式替换值（包括 null）；不隐式回退、创建会话或取得服务所有权。
        /// </summary>
        public ExecCtx<TCtx> WithExecutionScope(TCtx context, IBlackboardResolver blackboards,
            ITriggerCollectionResolver collections)
            => new ExecCtx<TCtx>(in this, context, blackboards, collections);

        /// <summary>
        /// 读取双精度载荷字段；没有该载荷类型的强类型访问器时使用通用入口。
        /// </summary>
        public bool TryGetPayloadDouble<TPayload>(in TPayload payload, int fieldId, out double value) where TPayload : struct
        {
            if (StronglyTypedPayloads != null && StronglyTypedPayloads.TryGetAccessor<TPayload>(out var accessor))
            {
                return accessor.TryGetDouble(in payload, fieldId, out value);
            }

            /*
             * 只有找不到该载荷类型的强类型访问器时才回退；字段未命中不会再查通用入口。
             */
            if (Payloads != null)
            {
                return Payloads.TryGetDouble(in payload, fieldId, out value);
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 读取整数载荷字段；已有强类型访问器拒绝该字段时直接返回失败。
        /// </summary>
        public bool TryGetPayloadInt<TPayload>(in TPayload payload, int fieldId, out int value) where TPayload : struct
        {
            if (StronglyTypedPayloads != null && StronglyTypedPayloads.TryGetAccessor<TPayload>(out var accessor))
            {
                return accessor.TryGetInt(in payload, fieldId, out value);
            }

            /*
             * 和浮点读取使用相同的回退边界，不因单个字段未命中切换访问器。
             */
            if (Payloads != null)
            {
                return Payloads.TryGetInt(in payload, fieldId, out value);
            }

            value = default;
            return false;
        }
    }
}

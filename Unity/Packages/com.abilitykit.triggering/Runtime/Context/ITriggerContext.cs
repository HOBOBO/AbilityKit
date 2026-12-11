using System;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Time;
using AbilityKit.Triggering.Runtime.Random;
using AbilityKit.Triggering.Variables.Numeric;
using AbilityKit.Triggering.Variables.Numeric.Expression;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Registry;

namespace AbilityKit.Triggering.Runtime.Context
{
    /// <summary>
    /// 触发器上下文接口
    /// </summary>
    public interface ITriggerContext
    {
        /// <summary>
        /// 为执行提供板标识对应的黑板解析器。
        /// </summary>
        IBlackboardResolver Blackboards { get; }
        /// <summary>
        /// 由宿主提供的事件总线，供读取和发布路径复用。
        /// </summary>
        IEventBus EventBus { get; }
        /// <summary>
        /// 宿主帧时钟，提供当前帧和时间换算。
        /// </summary>
        IFrameClock FrameClock { get; }
        /// <summary>
        /// 由宿主提供的随机流，不由该上下文接口隐式创建。
        /// </summary>
        IRandomProvider Random { get; }
        /// <summary>
        /// 执行条件或函数引用所需的委托注册表。
        /// </summary>
        FunctionRegistry Functions { get; }
        /// <summary>
        /// 执行动作引用所需的委托注册表。
        /// </summary>
        ActionRegistry Actions { get; }
        /// <summary>
        /// 用于解析事件载荷字段的通用访问器。
        /// </summary>
        IPayloadAccessorRegistry Payloads { get; }
        /// <summary>
        /// 按载荷类型定位的强类型字段访问器注册表。
        /// </summary>
        IStronglyTypedPayloadAccessorRegistry StronglyTypedPayloads { get; }
        /// <summary>
        /// 为诊断提供 ID 到可读名称的映射。
        /// </summary>
        IIdNameRegistry IdNames { get; }
        /// <summary>
        /// 运行时变量域查找入口。
        /// </summary>
        INumericVarDomainRegistry NumericDomains { get; }
        /// <summary>
        /// 运行时数值表达式的函数注册表。
        /// </summary>
        INumericRpnFunctionRegistry NumericFunctions { get; }
        /// <summary>
        /// 求值及执行时应采用的宿主策略。
        /// </summary>
        ExecPolicy Policy { get; }
        /// <summary>
        /// 执行传播和拒绝状态的控制对象。
        /// </summary>
        ExecutionControl Control { get; }
        /// <summary>
        /// 扩展动作需要查找宿主服务时使用的入口。
        /// </summary>
        IServiceProvider ServiceProvider { get; }
        /// <summary>
        /// 为执行阶段装配所需上下文及服务引用，不复制服务本身。
        /// </summary>
        ExecCtx<object> CreateExecContext(object userContext = null);
        /// <summary>
        /// 生成条件求值使用的上下文视图。
        /// </summary>
        PredicateEvalContext CreatePredicateContext(object userContext = null);
    }

    /// <summary>
    /// 条件评估上下文
    /// </summary>
    public sealed class PredicateEvalContext
    {
        /// <summary>
        /// 宿主装配时传入的类型化用户数据。
        /// </summary>
        public object UserContext { get; }
        /// <summary>
        /// 支持条件求值服务的触发器上下文。
        /// </summary>
        public ITriggerContext Context { get; }
        /// <summary>
        /// 运行时变量域查找入口。
        /// </summary>
        public INumericVarDomainRegistry NumericDomains { get; }
        /// <summary>
        /// 执行条件或函数引用所需的委托注册表。
        /// </summary>
        public FunctionRegistry Functions { get; }

        /// <summary>
        /// 保存用户数据与宿主上下文，条件求值时从后者取得服务。
        /// </summary>
        public PredicateEvalContext(
            object userContext,
            ITriggerContext context,
            INumericVarDomainRegistry numericDomains,
            FunctionRegistry functions)
        {
            UserContext = userContext;
            Context = context;
            NumericDomains = numericDomains;
            Functions = functions;
        }
    }
}

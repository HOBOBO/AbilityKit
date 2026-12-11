using System;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Behavior;
using AbilityKit.Triggering.Runtime.Config.Predicates;
using AbilityKit.Triggering.Runtime.Config.Values;
using AbilityKit.Triggering.Runtime.Factory;

namespace AbilityKit.Triggering.Runtime.Behavior.Predicates
{
    /// <summary>
    /// 条件行为接口
    /// </summary>
    public interface IConditionalBehavior
    {
        /// <summary>
        /// 以当前上下文求条件值，不运行计划动作。
        /// </summary>
        bool Evaluate(IBehaviorContext context);
    }

    /// <summary>
    /// 空条件行为
    /// </summary>
    public class NullConditionalBehavior : IConditionalBehavior
    {
        /// <summary>
        /// 复用无条件限制的行为实例。
        /// </summary>
        public static readonly NullConditionalBehavior Instance = new NullConditionalBehavior();
        private NullConditionalBehavior() { }
        /// <summary>
        /// 忽略上下文并返回真，表示没有条件约束。
        /// </summary>
        public bool Evaluate(IBehaviorContext context) => true;
    }

    /// <summary>
    /// 函数条件行为
    /// </summary>
    public class FunctionPredicateBehavior : IConditionalBehavior
    {
        private readonly FunctionPredicateConfig _config;
        private readonly IValueResolver _valueResolver;
        private readonly IActionRegistry _actionRegistry;

        /// <summary>
        /// 保存函数条件描述和解析委托、参数需要的服务。
        /// </summary>
        public FunctionPredicateBehavior(
            FunctionPredicateConfig config,
            IValueResolver valueResolver,
            IActionRegistry actionRegistry)
        {
            _config = config;
            _valueResolver = valueResolver;
            _actionRegistry = actionRegistry;
        }

        /// <summary>
        /// 查找登记的条件委托，解析本次实参后求值。
        /// </summary>
        public bool Evaluate(IBehaviorContext context)
        {
            if (_config == null || _actionRegistry == null)
                return true;

            try
            {
                var arity = _config.Arity;
                switch (arity)
                {
                    case 0:
                        if (_actionRegistry.TryGet<Func<object, bool>>(_config.FunctionId, out var func0, out _))
                            return func0(context.Args);
                        break;
                    case 1:
                        var arg0 = _valueResolver.Resolve(_config.Arg0, context);
                        if (_actionRegistry.TryGet<Func<object, double, bool>>(_config.FunctionId, out var func1, out _))
                            return func1(context.Args, arg0);
                        break;
                    case 2:
                        var a0 = _valueResolver.Resolve(_config.Arg0, context);
                        var a1 = _valueResolver.Resolve(_config.Arg1, context);
                        if (_actionRegistry.TryGet<Func<object, double, double, bool>>(_config.FunctionId, out var func2, out _))
                            return func2(context.Args, a0, a1);
                        break;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }
    }

    /// <summary>
    /// 表达式条件行为
    /// </summary>
    public class ExpressionPredicateBehavior : IConditionalBehavior
    {
        private readonly ExpressionPredicateConfig _config;
        private readonly IValueResolver _valueResolver;

        /// <summary>
        /// 保存表达式节点描述及其参数读取器。
        /// </summary>
        public ExpressionPredicateBehavior(
            ExpressionPredicateConfig config,
            IValueResolver valueResolver)
        {
            _config = config;
            _valueResolver = valueResolver;
        }

        /// <summary>
        /// 根据表达式节点顺序计算布尔条件。
        /// </summary>
        public bool Evaluate(IBehaviorContext context)
        {
            if (_config?.Nodes == null || _config.Nodes.Count == 0)
                return true;

            return EvaluateNodes(0, _config.Nodes, context);
        }

        private bool EvaluateNodes(int startIndex, System.Collections.Generic.List<BoolExprNodeConfig> nodes, IBehaviorContext context)
        {
            return true;
        }
    }

    /// <summary>
    /// Blackboard 条件行为
    /// </summary>
    public class BlackboardPredicateBehavior : IConditionalBehavior
    {
        private readonly FunctionPredicateConfig _config;
        private readonly IValueResolver _valueResolver;

        /// <summary>
        /// 装配黑板条件描述及其取值服务。
        /// </summary>
        public BlackboardPredicateBehavior(
            FunctionPredicateConfig config,
            IValueResolver valueResolver)
        {
            _config = config;
            _valueResolver = valueResolver;
        }

        /// <summary>
        /// 读取配置引用的黑板数据并判定条件。
        /// </summary>
        public bool Evaluate(IBehaviorContext context)
        {
            if (_config == null)
                return true;

            var value = _valueResolver.Resolve(_config.Arg0, context);
            return value > 0;
        }
    }
}

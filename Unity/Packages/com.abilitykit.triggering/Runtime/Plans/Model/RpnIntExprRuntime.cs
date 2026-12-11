using System;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 在运行时持有数值后缀计划，并为后续求值复用已解析的节点。
    /// </summary>
    public sealed class RpnNumericExprRuntime
    {
        private readonly RpnNumericExprPlan _plan;
        private RpnNumericNode[] _cached;

        /// <summary>
        /// 保存待解析或已编译的计划用于后续执行。
        /// </summary>
        public RpnNumericExprRuntime(RpnNumericExprPlan plan)
        {
            _plan = plan;
        }

        /// <summary>
        /// 以这次调用的事件参数与上下文解析操作数并求得结果。
        /// </summary>
        public double Eval<TArgs, TCtx>(in TArgs args, in ExecCtx<TCtx> ctx,
            Func<string, int> payloadFieldIdResolver = null,
            Func<string, int> blackboardDomainIdResolver = null,
            Func<string, int> blackboardKeyIdResolver = null)
        {
            var nodes = _plan.Nodes;
            if (nodes == null)
            {
                if (_cached == null)
                {
                    if (!string.Equals(_plan.ExprLang, RpnNumericExprParser.LangRpnV1, StringComparison.Ordinal))
                        throw new InvalidOperationException("Unsupported expr lang: " + _plan.ExprLang);
                    _cached = RpnNumericExprParser.Parse(_plan.ExprText, payloadFieldIdResolver, blackboardDomainIdResolver, blackboardKeyIdResolver);
                }

                nodes = _cached;
            }

            return RpnNumericExprEval.Eval<TArgs, TCtx>(nodes, in args, in ctx);
        }
    }
}

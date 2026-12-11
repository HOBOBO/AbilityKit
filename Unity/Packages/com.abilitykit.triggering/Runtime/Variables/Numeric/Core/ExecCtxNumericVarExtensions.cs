using System;

namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 通过当前执行上下文将变量引用路由给对应域，不持有变量值。
    /// </summary>
    public static class ExecCtxNumericVarExtensions
    {
        /// <summary>
        /// 在当前上下文按域和键读取变量；没有域或域拒绝读取时返回 false。
        /// </summary>
        public static bool TryGetNumericVar<TCtx>(this in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, in NumericVarRef varRef, out double value)
        {
            value = 0d;
            if (string.IsNullOrEmpty(varRef.DomainId) || string.IsNullOrEmpty(varRef.Key)) return false;

            var registry = ctx.NumericDomains ?? DefaultNumericVarDomainRegistry.Instance;
            if (!registry.TryGetDomain(varRef.DomainId, out var domain) || domain == null) return false;

            return domain.TryGet(in ctx, varRef.Key, out value);
        }

        /// <summary>
        /// 在当前上下文按域和键读取变量；没有域或域拒绝读取时返回 false。
        /// </summary>
        public static bool TryGetNumericVar<TCtx>(this in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, string domainId, string key, out double value)
        {
            return TryGetNumericVar(in ctx, new NumericVarRef(domainId, key), out value);
        }

        /// <summary>
        /// 在当前上下文向对应变量域提交写入；不在找不到域时创建变量存储。
        /// </summary>
        public static bool TrySetNumericVar<TCtx>(this in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, in NumericVarRef varRef, double value)
        {
            if (string.IsNullOrEmpty(varRef.DomainId) || string.IsNullOrEmpty(varRef.Key)) return false;

            var registry = ctx.NumericDomains ?? DefaultNumericVarDomainRegistry.Instance;
            if (!registry.TryGetDomain(varRef.DomainId, out var domain) || domain == null) return false;

            return domain.TrySet(in ctx, varRef.Key, value);
        }

        /// <summary>
        /// 在当前上下文向对应变量域提交写入；不在找不到域时创建变量存储。
        /// </summary>
        public static bool TrySetNumericVar<TCtx>(this in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, string domainId, string key, double value)
        {
            return TrySetNumericVar(in ctx, new NumericVarRef(domainId, key), value);
        }
    }
}

using System;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 用宿主委托实现触发器；条件与动作由运行器分别调用。
    /// </summary>
    public sealed class DelegateTrigger<TArgs, TCtx> : ITrigger<TArgs, TCtx>
    {
        private readonly Func<TArgs, ExecCtx<TCtx>, bool> _predicate;
        private readonly Action<TArgs, ExecCtx<TCtx>> _actions;

        /// <summary>
        /// 保存条件和动作委托；缺省条件恒通过，缺省动作不执行操作。
        /// </summary>
        public DelegateTrigger(Func<TArgs, ExecCtx<TCtx>, bool> predicate, Action<TArgs, ExecCtx<TCtx>> actions)
        {
            _predicate = predicate;
            _actions = actions;
        }

        /// <summary>
        /// 求值但不调用动作；条件委托异常由调用方处理。
        /// </summary>
        public bool Evaluate(in TArgs args, in ExecCtx<TCtx> ctx)
        {
            return _predicate == null || _predicate(args, ctx);
        }

        /// <summary>
        /// 直接调用动作，不重复评估条件，也不拦截委托异常。
        /// </summary>
        public void Execute(in TArgs args, in ExecCtx<TCtx> ctx)
        {
            _actions?.Invoke(args, ctx);
        }
    }
}

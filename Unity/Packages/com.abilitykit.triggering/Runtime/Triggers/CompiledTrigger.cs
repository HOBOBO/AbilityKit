using System;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 将已构造的条件与动作委托作为触发器执行；本类型不负责生成委托。
    /// </summary>
    public sealed class CompiledTrigger<TArgs, TCtx> : ITrigger<TArgs, TCtx>
    {
        /// <summary>
        /// 需要评估的条件委托；空值表示无条件通过。
        /// </summary>
        public readonly Func<TArgs, ExecCtx<TCtx>, bool> Predicate;
        /// <summary>
        /// 由执行入口调用的动作委托；允许为空。
        /// </summary>
        public readonly Action<TArgs, ExecCtx<TCtx>> Actions;

        /// <summary>
        /// 保存传入委托，不在构造时评估或执行。
        /// </summary>
        public CompiledTrigger(Func<TArgs, ExecCtx<TCtx>, bool> predicate, Action<TArgs, ExecCtx<TCtx>> actions)
        {
            Predicate = predicate;
            Actions = actions;
        }

        /// <summary>
        /// 无条件委托时返回 true；否则直接返回委托的求值结果。
        /// </summary>
        public bool Evaluate(in TArgs args, in ExecCtx<TCtx> ctx)
        {
            return Predicate == null || Predicate(args, ctx);
        }

        /// <summary>
        /// 直接调用非空动作委托，条件门控和异常处理由调用方负责。
        /// </summary>
        public void Execute(in TArgs args, in ExecCtx<TCtx> ctx)
        {
            Actions?.Invoke(args, ctx);
        }
    }
}

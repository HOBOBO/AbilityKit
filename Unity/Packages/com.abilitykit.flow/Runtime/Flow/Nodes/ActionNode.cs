using System;

namespace AbilityKit.Ability.Flow.Nodes
{
    /// <summary>
    /// 将节点生命周期委托给调用方；未提供推进委托时报告成功。
    /// </summary>
    public sealed class ActionNode : IFlowNode
    {
        private readonly Action<FlowContext> _onEnter;
        private readonly Func<FlowContext, float, FlowStatus> _onTick;
        private readonly Action<FlowContext> _onExit;
        private readonly Action<FlowContext> _onInterrupt;

        /// <summary>
        /// 绑定各生命周期阶段的可选委托；构造时不执行它们。
        /// </summary>
        public ActionNode(Action<FlowContext> onEnter = null, Func<FlowContext, float, FlowStatus> onTick = null, Action<FlowContext> onExit = null, Action<FlowContext> onInterrupt = null)
        {
            _onEnter = onEnter;
            _onTick = onTick;
            _onExit = onExit;
            _onInterrupt = onInterrupt;
        }

        /// <summary>
        /// 同步调用可选进入动作。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _onEnter?.Invoke(ctx);
        }

        /// <summary>
        /// 将本步秒数和上下文传给推进委托并返回其结果；未配置委托时返回成功。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            if (_onTick != null) return _onTick(ctx, deltaTime);
            return FlowStatus.Succeeded;
        }

        /// <summary>
        /// 同步调用可选退出动作；不会改用中断动作。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            _onExit?.Invoke(ctx);
        }

        /// <summary>
        /// 同步调用可选中断动作；不会补调退出动作。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            _onInterrupt?.Invoke(ctx);
        }
    }
}

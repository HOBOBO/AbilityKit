using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 将流程节点各阶段转发给可选委托；无推进委托时首次推进即报告成功。
    /// </summary>
    public sealed class DoNode : IFlowNode
    {
        private readonly Action<FlowContext> _onEnter;
        private readonly Func<FlowContext, float, FlowStatus> _onTick;
        private readonly Action<FlowContext> _onExit;
        private readonly Action<FlowContext> _onInterrupt;

        /// <summary>
        /// 保存可选的进入、推进、退出和中断委托，构造时不调用它们。
        /// </summary>
        public DoNode(Action<FlowContext> onEnter = null, Func<FlowContext, float, FlowStatus> onTick = null, Action<FlowContext> onExit = null, Action<FlowContext> onInterrupt = null)
        {
            _onEnter = onEnter;
            _onTick = onTick;
            _onExit = onExit;
            _onInterrupt = onInterrupt;
        }

        /// <summary>
        /// 在调用线程同步执行进入委托；未配置时无操作。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _onEnter?.Invoke(ctx);
        }

        /// <summary>
        /// 将上下文和推进秒数交给委托并返回其状态；未配置时返回成功。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            if (_onTick != null) return _onTick(ctx, deltaTime);
            return FlowStatus.Succeeded;
        }

        /// <summary>
        /// 同步调用正常退出委托；不回退到中断委托。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            _onExit?.Invoke(ctx);
        }

        /// <summary>
        /// 同步调用中断委托；不自动调用正常退出委托。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            _onInterrupt?.Invoke(ctx);
        }
    }
}

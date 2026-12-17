using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 每步先检查条件；条件为真时执行可选工作并继续运行，为假则结束。
    /// </summary>
    public sealed class TickWhileNode : IFlowNode
    {
        private readonly Action<FlowContext> _onEnter;
        private readonly Action<FlowContext, float> _onTick;
        private readonly Func<FlowContext, bool> _while;
        private readonly Action<FlowContext> _onExit;
        private readonly Action<FlowContext> _onInterrupt;

        /// <summary>
        /// 保存必需的继续条件和可选生命周期回调；构造时不调用回调。
        /// </summary>
        public TickWhileNode(
            Func<FlowContext, bool> @while,
            Action<FlowContext, float> onTick,
            Action<FlowContext> onEnter = null,
            Action<FlowContext> onExit = null,
            Action<FlowContext> onInterrupt = null)
        {
            _while = @while ?? throw new ArgumentNullException(nameof(@while));
            _onTick = onTick;
            _onEnter = onEnter;
            _onExit = onExit;
            _onInterrupt = onInterrupt;
        }

        /// <summary>
        /// 同步执行可选进入回调，不检查继续条件。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _onEnter?.Invoke(ctx);
        }

        /// <summary>
        /// 先检查继续条件；为假时直接成功，为真时调用可选推进动作并返回运行中。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            if (!_while(ctx)) return FlowStatus.Succeeded;
            _onTick?.Invoke(ctx, deltaTime);
            return FlowStatus.Running;
        }

        /// <summary>
        /// 同步调用可选退出回调。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            _onExit?.Invoke(ctx);
        }

        /// <summary>
        /// 同步调用可选中断回调，不自动调用退出回调。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            _onInterrupt?.Invoke(ctx);
        }
    }
}

using System;

namespace AbilityKit.Ability.Flow.Nodes
{
    /// <summary>
    /// 每次推进检查条件，条件为真时结束等待；不主动调度下一步。
    /// </summary>
    public sealed class WaitUntilNode : IFlowNode
    {
        private readonly Func<FlowContext, bool> _predicate;

        /// <summary>
        /// 保存必需的结束条件委托。
        /// </summary>
        public WaitUntilNode(Func<FlowContext, bool> predicate)
        {
            _predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
        }

        /// <summary>
        /// 进入时不执行条件检查。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
        }

        /// <summary>
        /// 按当前上下文检查条件；为真返回成功，否则保持运行中，不累计时间。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            return _predicate(ctx) ? FlowStatus.Succeeded : FlowStatus.Running;
        }

        /// <summary>
        /// 正常退出不执行额外清理。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
        }

        /// <summary>
        /// 中断不改变条件背后的状态，也不再执行检查。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
        }
    }
}

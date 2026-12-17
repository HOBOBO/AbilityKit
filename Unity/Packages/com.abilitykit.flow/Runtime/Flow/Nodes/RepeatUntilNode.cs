using System;

namespace AbilityKit.Ability.Flow.Nodes
{
    /// <summary>
    /// 先推进工作再检查结束条件，每次调用至多执行一次动作，不在内部循环。
    /// </summary>
    public sealed class RepeatUntilNode : IFlowNode
    {
        private readonly Action<FlowContext, float> _onTick;
        private readonly Func<FlowContext, bool> _until;

        /// <summary>
        /// 保存可选推进动作和必需的结束条件。
        /// </summary>
        public RepeatUntilNode(Action<FlowContext, float> onTick, Func<FlowContext, bool> until)
        {
            _onTick = onTick;
            _until = until ?? throw new ArgumentNullException(nameof(until));
        }

        /// <summary>
        /// 进入时不执行动作或判定条件。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
        }

        /// <summary>
        /// 执行可选动作后检查条件；为真时返回成功，否则请求后续推进。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            _onTick?.Invoke(ctx, deltaTime);
            return _until(ctx) ? FlowStatus.Succeeded : FlowStatus.Running;
        }

        /// <summary>
        /// 不附加正常退出处理。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
        }

        /// <summary>
        /// 不附加中断处理，不撤销先前执行的工作。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
        }
    }
}

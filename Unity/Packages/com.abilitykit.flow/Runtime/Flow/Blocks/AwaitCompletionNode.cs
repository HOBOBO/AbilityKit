using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 等待外部完成信号，并在节点活动期间将信号绑定到本次流程的唤醒句柄。
    /// </summary>
    public sealed class AwaitCompletionNode : IFlowNode
    {
        private readonly Func<FlowContext, FlowCompletion> _get;

        /// <summary>
        /// 保存非空信号获取委托；同一次节点运行的各个阶段应取得同一个信号对象。
        /// </summary>
        public AwaitCompletionNode(Func<FlowContext, FlowCompletion> get)
        {
            _get = get ?? throw new ArgumentNullException(nameof(get));
        }

        /// <summary>
        /// 读取完成信号和当前唤醒句柄并建立绑定，不修改信号的完成状态。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            var completion = _get(ctx);
            completion.AttachWakeUp(ctx.Get<FlowWakeUp>());
        }

        /// <summary>
        /// 未完成时继续等待，完成后按信号结果返回成功或失败；不累计推进时间。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            var c = _get(ctx);
            if (!c.IsDone) return FlowStatus.Running;
            return c.Succeeded ? FlowStatus.Succeeded : FlowStatus.Failed;
        }

        /// <summary>
        /// 正常结束时解除唤醒绑定，不重置信号结果。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            var c = _get(ctx);
            c.DetachWakeUp();
        }

        /// <summary>
        /// 中断等待时解除唤醒绑定，不取消信号背后的工作。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            var c = _get(ctx);
            c.DetachWakeUp();
        }
    }
}

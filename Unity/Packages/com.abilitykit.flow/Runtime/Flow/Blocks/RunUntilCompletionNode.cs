using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 每次推进先执行可选工作，再检查外部完成信号；活动期间绑定唤醒句柄。
    /// </summary>
    public sealed class RunUntilCompletionNode : IFlowNode
    {
        private readonly Func<FlowContext, FlowCompletion> _getCompletion;
        private readonly Action<FlowContext, float> _tick;

        /// <summary>
        /// 保存非空信号获取委托和可选推进动作；同一次运行应始终取得同一个信号对象。
        /// </summary>
        public RunUntilCompletionNode(Func<FlowContext, FlowCompletion> getCompletion, Action<FlowContext, float> tick)
        {
            _getCompletion = getCompletion ?? throw new ArgumentNullException(nameof(getCompletion));
            _tick = tick;
        }

        /// <summary>
        /// 绑定当前流程的唤醒句柄，以便完成信号请求再次推进。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _getCompletion(ctx).AttachWakeUp(ctx.Get<FlowWakeUp>());
        }

        /// <summary>
        /// 先调用推进动作，再读取信号并返回等待、成功或失败状态，即使进入本次推进前信号已完成也会先调用动作。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            _tick?.Invoke(ctx, deltaTime);

            var c = _getCompletion(ctx);
            if (!c.IsDone) return FlowStatus.Running;
            return c.Succeeded ? FlowStatus.Succeeded : FlowStatus.Failed;
        }

        /// <summary>
        /// 正常退出时解除唤醒绑定，保留信号结果。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            _getCompletion(ctx).DetachWakeUp();
        }

        /// <summary>
        /// 中断节点时解除唤醒绑定，不取消外部工作。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            _getCompletion(ctx).DetachWakeUp();
        }
    }
}

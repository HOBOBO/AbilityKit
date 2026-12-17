using System;

namespace AbilityKit.Ability.Flow.Nodes
{
    /// <summary>
    /// 按推进增量累计等待时间，不读取系统时钟。
    /// </summary>
    public sealed class WaitSecondsNode : IFlowNode
    {
        private readonly float _seconds;
        private float _elapsed;

        /// <summary>
        /// 保存等待秒数，拒绝负时长。
        /// </summary>
        public WaitSecondsNode(float seconds)
        {
            if (seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
            _seconds = seconds;
        }

        /// <summary>
        /// 重置累计时间，供本次运行重新等待。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _elapsed = 0f;
        }

        /// <summary>
        /// 累加本步秒数；累计值达到配置时长后成功，否则继续等待。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            _elapsed += deltaTime;
            return _elapsed >= _seconds ? FlowStatus.Succeeded : FlowStatus.Running;
        }

        /// <summary>
        /// 正常退出不持有待释放的资源。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
        }

        /// <summary>
        /// 中断不涉及计时器或回调取消；再次进入时才重置累计时间。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
        }
    }
}

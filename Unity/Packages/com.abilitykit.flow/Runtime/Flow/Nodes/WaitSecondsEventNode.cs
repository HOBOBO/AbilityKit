using System;
using System.Threading;

namespace AbilityKit.Ability.Flow.Nodes
{
    /// <summary>
    /// 使用系统计时器而非流程时间等待；到期后请求唤醒。
    /// 推进器要求串行访问；调用方必须保证唤醒不会与运行器的其他操作并发。
    /// </summary>
    public sealed class WaitSecondsEventNode : IFlowNode
    {
        private readonly float _seconds;
        private volatile bool _done;
        private Timer _timer;
        private SynchronizationContext _sync;

        /// <summary>
        /// 保存等待秒数；负值无效，零时长在进入时完成。
        /// </summary>
        public WaitSecondsEventNode(float seconds)
        {
            if (seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
            _seconds = seconds;
        }

        /// <summary>
        /// 清空完成标记并捕获当前同步上下文；零时长立即请求唤醒。
        /// 非零时长到期后向捕获的上下文投递唤醒；若未捕获上下文，则在计时器回调线程尝试唤醒。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _done = false;
            _sync = SynchronizationContext.Current;

            if (_seconds <= 0f)
            {
                _done = true;
                ctx.TryGet(out FlowWakeUp wakeUp);
                wakeUp?.Wake();
                return;
            }

            _timer?.Dispose();
            _timer = new Timer(
                _ =>
                {
                    _done = true;

                    void WakeOnContext()
                    {
                        if (!ctx.TryGet(out FlowWakeUp wakeUp)) return;
                        wakeUp.Wake();
                    }

                    if (_sync != null)
                    {
                        _sync.Post(_ => WakeOnContext(), null);
                    }
                    else
                    {
                        WakeOnContext();
                    }
                },
                state: null,
                dueTime: TimeSpan.FromSeconds(_seconds),
                period: Timeout.InfiniteTimeSpan
            );
        }

        /// <summary>
        /// 只读取计时器完成标记，不使用推进增量。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            return _done ? FlowStatus.Succeeded : FlowStatus.Running;
        }

        /// <summary>
        /// 释放计时器，不等待已经开始或已投递的回调。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            _timer?.Dispose();
            _timer = null;
        }

        /// <summary>
        /// 中断时释放计时器；不保证撤回已开始或已投递的回调。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}

using System;
using AbilityKit.HFSM;

namespace AbilityKit.Ability.Flow
{
    /// <summary>
    /// 由宿主串行驱动的兼容状态机适配器，按入队顺序派发事件后再推进状态逻辑。
    /// </summary>
    /// <remarks>
    /// 不拥有上下文或状态机，也不回滚回调的副作用。
    /// 回调可以入队，但不能重入同一适配器的启动、停止、推进或释放操作。
    /// </remarks>
    public sealed class StateMachineFlowRunner<TOwnId, TStateId, TEvent> : IDisposable
    {
        private readonly FlowContext _ctx;
        private readonly StateMachine<TOwnId, TStateId, TEvent> _machine;
        private readonly FlowEventQueue<TEvent> _events;

        private bool _started;
        private bool _isExecuting;

        /// <summary>
        /// 绑定宿主提供的上下文、状态机和供本适配器消费及清空的事件队列，不启动状态机。
        /// </summary>
        public StateMachineFlowRunner(FlowContext ctx, StateMachine<TOwnId, TStateId, TEvent> machine, FlowEventQueue<TEvent> events)
        {
            _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            _events = events ?? throw new ArgumentNullException(nameof(events));
        }

        /// <summary>
        /// 获取宿主提供的上下文；停止时不会清空其中的数据。
        /// </summary>
        public FlowContext Context => _ctx;

        /// <summary>
        /// 获取底层兼容状态机；运行期间由适配器推进。
        /// </summary>
        public StateMachine<TOwnId, TStateId, TEvent> Machine => _machine;

        /// <summary>
        /// 获取生产者使用的事件队列；停止当前运行时丢弃积压事件。
        /// </summary>
        public FlowEventQueue<TEvent> Events => _events;

        /// <summary>
        /// 同步进入状态机，已启动时不重复进入；进入异常直接传播，不恢复状态机。
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// 同一适配器正在执行启动、停止或推进时重入。
        /// </exception>
        public void Start()
        {
            EnsureNotExecuting();
            if (_started) return;

            _isExecuting = true;
            _started = true;
            try
            {
                _machine.OnEnter();
            }
            finally
            {
                _isExecuting = false;
            }
        }

        /// <summary>
        /// 停止已启动的运行并尝试退出状态机；即使退出失败也清空队列，再传播原异常。
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// 同一适配器正在执行启动、停止或推进时重入。
        /// </exception>
        public void Stop()
        {
            EnsureNotExecuting();
            if (!_started) return;

            _isExecuting = true;
            _started = false;
            try
            {
                _machine.OnExit();
            }
            finally
            {
                _events.Clear();
                _isExecuting = false;
            }
        }

        /// <summary>
        /// 运行时排空队列并推进一次状态逻辑。兼容状态机自行计时，本入口不消费传入的步长。
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// 同一适配器正在执行启动、停止或推进时重入。
        /// </exception>
        public void Step(float deltaTime)
        {
            EnsureNotExecuting();
            if (!_started) return;

            _isExecuting = true;
            try
            {
                while (_events.TryDequeue(out var queuedEvent))
                {
                    _machine.Trigger(queuedEvent);
                }

                _machine.OnLogic();
            }
            finally
            {
                _isExecuting = false;
            }
        }

        /// <summary>
        /// 等价于停止当前运行，不释放宿主提供的对象。
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// 同一适配器正在执行启动、停止或推进时重入。
        /// </exception>
        public void Dispose()
        {
            Stop();
        }

        private void EnsureNotExecuting()
        {
            if (_isExecuting)
                throw new InvalidOperationException("不能在状态机回调中重入同一 Flow 适配器。");
        }
    }
}

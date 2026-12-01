#nullable enable annotations

using System;

namespace AbilityKit.Ability.Flow.Nodes
{
    /// <summary>
    /// 在流程驱动线程订阅回调，每次进入只接收当前订阅的首个完成结果。
    /// </summary>
    public sealed class AwaitCallbackNode : IFlowNode
    {
        /// <summary>
        /// 注册完成回调，可在订阅期间同步完成；返回用于取消订阅的资源，若无资源可返回空值。
        /// </summary>
        public delegate IDisposable SubscribeDelegate(FlowContext ctx, Action<bool> complete);

        /// <summary>
        /// 保存单次订阅的完成状态；外部持有完成委托时不需要引用节点。
        /// </summary>
        private sealed class CallbackActivation
        {
            private FlowWakeUp? _wakeUp;

            /// <summary>
            /// 绑定本次进入所在运行的唤醒句柄。
            /// </summary>
            public CallbackActivation(FlowWakeUp wakeUp)
            {
                _wakeUp = wakeUp;
            }

            /// <summary>
            /// 保存已经接收的首个结果；尚未完成时为运行中。
            /// </summary>
            public FlowStatus Status { get; private set; } = FlowStatus.Running;

            /// <summary>
            /// 在唤醒前提交首个结果，忽略重复或已经失效的回调。
            /// </summary>
            public void Complete(bool succeeded)
            {
                if (_wakeUp == null || Status != FlowStatus.Running) return;

                Status = succeeded ? FlowStatus.Succeeded : FlowStatus.Failed;
                _wakeUp.Wake();
            }

            /// <summary>
            /// 断开唤醒句柄，使旧回调失效。
            /// </summary>
            public void Invalidate() => _wakeUp = null;
        }

        private readonly SubscribeDelegate _subscribe;
        private IDisposable? _subscription;
        private CallbackActivation? _activation;

        /// <summary>
        /// 创建节点并指定每次进入时使用的订阅委托。
        /// </summary>
        public AwaitCallbackNode(SubscribeDelegate subscribe)
        {
            _subscribe = subscribe ?? throw new ArgumentNullException(nameof(subscribe));
        }

        /// <summary>
        /// 创建独立的回调状态并订阅；订阅抛错时使已交出的完成回调失效。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            var activation = new CallbackActivation(ctx.Get<FlowWakeUp>());
            _activation = activation;
            try
            {
                _subscription = _subscribe(ctx, activation.Complete);
            }
            catch
            {
                activation.Invalidate();
                throw;
            }
        }

        /// <summary>
        /// 读取当前订阅的完成状态，不使用步长。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime) =>
            _activation?.Status ?? FlowStatus.Running;

        /// <summary>
        /// 正常退出时先使回调失效，再释放订阅资源。
        /// </summary>
        public void Exit(FlowContext ctx) => ReleaseSubscription();

        /// <summary>
        /// 中断时先使回调失效，再释放订阅资源。
        /// </summary>
        public void Interrupt(FlowContext ctx) => ReleaseSubscription();

        private void ReleaseSubscription()
        {
            _activation?.Invalidate();
            var subscription = _subscription;
            _subscription = null;
            subscription?.Dispose();
        }
    }
}

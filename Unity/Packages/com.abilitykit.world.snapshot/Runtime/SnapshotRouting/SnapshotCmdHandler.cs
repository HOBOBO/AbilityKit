using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 将快照路由的类型化订阅绑定到装配上下文，每个操作码只保留一个命令处理器。
    /// </summary>
    public sealed class SnapshotCmdHandler : IDisposable, ISnapshotCmdHandlerRegistry
    {
        private readonly object _ctx;
        private readonly ISnapshotDispatcher _dispatcher;
        private readonly Dictionary<int, IDisposable> _subscriptions = new Dictionary<int, IDisposable>();

        /// <summary>
        /// 保存回调上下文并借用具体派发器；调用方仍负责派发器的生命周期。
        /// </summary>
        public SnapshotCmdHandler(object ctx, FrameSnapshotDispatcher dispatcher)
        {
            _ctx = ctx;
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        /// <summary>
        /// 绑定回调上下文和外部派发接口，此时尚未创建命令订阅。
        /// </summary>
        public SnapshotCmdHandler(object ctx, ISnapshotDispatcher dispatcher)
        {
            _ctx = ctx;
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        /// <summary>
        /// 撤销持有的命令订阅，不释放派发器；单次撤销失败会记录并继续处理其余订阅。
        /// </summary>
        public void Dispose()
        {
            foreach (var kv in _subscriptions)
            {
                try
                {
                    kv.Value?.Dispose();
                }
                catch (Exception ex)
                {
                    AbilityKit.Core.Logging.Log.Exception(ex);
                }
            }
            _subscriptions.Clear();
        }

        /// <summary>
        /// 订阅已有的类型化路由，并在回调时提供构造时保存的上下文。
        /// </summary>
        /// <exception cref="InvalidOperationException">同一操作码已有命令处理器，或派发器拒绝路由订阅。</exception>
        public void Register<T>(int opCode, Action<object, ISnapshotEnvelope, T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            if (_subscriptions.ContainsKey(opCode))
            {
                throw new InvalidOperationException($"CmdHandler already registered: opCode={opCode}");
            }

            var sub = _dispatcher.Subscribe<T>(opCode, (envelope, payload) =>
            {
                handler(_ctx, envelope, payload);
            });

            _subscriptions[opCode] = sub;
        }

        void ISnapshotCmdHandlerRegistry.RegisterCmdHandler<T>(int opCode, Action<object, ISnapshotEnvelope, T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Register<T>(opCode, handler);
        }
    }
}

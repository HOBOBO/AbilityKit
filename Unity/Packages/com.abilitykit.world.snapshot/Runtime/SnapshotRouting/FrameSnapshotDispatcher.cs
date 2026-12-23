using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Lifetime;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 按 opCode 派发快照信封。
    ///
    /// 说明：
    /// - 该类型与传输层和会话无关，调用 <see cref="Feed"/> 将信封推入派发器。
    /// - 解码器按 opCode 注册，处理器订阅类型化载荷。
    /// </summary>
    public sealed class FrameSnapshotDispatcher : IDisposable, ISnapshotDecoderRegistry, ISnapshotDispatcher
    {
        private readonly Dictionary<int, IRoute> _routes = new Dictionary<int, IRoute>();

        /// <summary>
        /// 收到非空信封时同步触发，即使信封不携带快照。
        /// </summary>
        public event Action<ISnapshotEnvelope> FrameReceived;

        /// <summary>
        /// 信封携带快照时同步触发，先于类型化路由派发。
        /// </summary>
        public event Action<ISnapshotEnvelope, WorldStateSnapshot> SnapshotReceived;

        /// <summary>
        /// 快照的操作码没有对应路由时触发；解码失败不会触发此事件。
        /// </summary>
        public event Action<int> NoRouteForOpCode;

        /// <summary>
        /// 尝试从原始快照读取类型化载荷；返回假时不派发载荷。
        /// </summary>
        public delegate bool TryDecode<T>(in WorldStateSnapshot snap, out T value);

        void ISnapshotDecoderRegistry.RegisterDecoder<T>(int opCode, ISnapshotDecoderRegistry.TryDecode<T> decoder)
        {
            if (decoder == null) throw new ArgumentNullException(nameof(decoder));
            Register<T>(opCode, (in WorldStateSnapshot snap, out T value) => decoder(in snap, out value));
        }

        /// <summary>
        /// 为操作码设置解码器；允许替换同载荷类型的解码器并保留订阅。
        /// </summary>
        /// <exception cref="InvalidOperationException">操作码已绑定到不同载荷类型。</exception>
        public void Register<T>(int opCode, TryDecode<T> decoder)
        {
            if (decoder == null) throw new ArgumentNullException(nameof(decoder));

            if (_routes.TryGetValue(opCode, out var existing))
            {
                if (existing is Route<T> typed)
                {
                    typed.Decoder = decoder;
                    return;
                }

                throw new InvalidOperationException($"Snapshot route type mismatch: opCode={opCode} existing={existing.PayloadType.FullName} new={typeof(T).FullName}");
            }

            _routes[opCode] = new Route<T>(decoder);
        }

        /// <summary>
        /// 为已注册的路由追加类型化回调；相同回调可独立注册多次，按注册顺序执行。
        /// </summary>
        /// <remarks>
        /// 回调异常记录到日志；允许回调内释放已有订阅，未执行的已释放回调立即停止。
        /// 释放不改变其余回调的顺序；回调内新增订阅的派发时机不在本契约内。
        /// </remarks>
        /// <exception cref="InvalidOperationException">路由未注册或载荷类型不匹配。</exception>
        /// <returns>仅撤销本次注册的令牌，可重复释放。</returns>
        public IDisposable Subscribe<T>(int opCode, Action<ISnapshotEnvelope, T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            if (!_routes.TryGetValue(opCode, out var raw))
            {
                throw new InvalidOperationException($"Snapshot route not registered: opCode={opCode} type={typeof(T).FullName}");
            }

            if (raw is not Route<T> route)
            {
                throw new InvalidOperationException($"Snapshot route type mismatch: opCode={opCode} expected={typeof(T).FullName} actual={raw.PayloadType.FullName}");
            }

            var registration = new HandlerRegistration<T>(route, handler);
            route.Add(registration);
            return DisposableRegistration.Create(
                registration,
                static entry => entry.Route.Remove(entry));
        }

        /// <summary>
        /// 提供对称的释放入口；不清除已注册的路由或订阅。
        /// </summary>
        public void Dispose()
        {
        }

        /// <summary>
        /// 在调用线程依次通知信封事件、快照事件和类型化订阅；忽略空信封。
        /// </summary>
        /// <remarks>
        /// 事件和解码器抛出的异常传给调用方，类型化订阅抛出的异常单独记录。
        /// </remarks>
        public void Feed(ISnapshotEnvelope envelope)
        {
            if (envelope == null) return;
            OnEnvelope(envelope);
        }

        private void OnEnvelope(ISnapshotEnvelope envelope)
        {
            FrameReceived?.Invoke(envelope);

            if (!envelope.Snapshot.HasValue) return;
            var snap = envelope.Snapshot.Value;

            SnapshotReceived?.Invoke(envelope, snap);

            if (_routes.TryGetValue(snap.OpCode, out var route) && route != null)
            {
                route.Dispatch(envelope, in snap);
            }
            else
            {
                NoRouteForOpCode?.Invoke(snap.OpCode);
            }
        }

        /// <summary>
        /// 隐藏具体载荷类型，使不同类型的路由可按操作码存入同一张表。
        /// </summary>
        private interface IRoute
        {
            Type PayloadType { get; }
            void Dispatch(ISnapshotEnvelope envelope, in WorldStateSnapshot snap);
        }

        /// <summary>
        /// 为同一载荷类型保存解码器和有序订阅；没有订阅时跳过解码。
        /// </summary>
        private sealed class Route<T> : IRoute
        {
            private readonly List<HandlerRegistration<T>> _handlers = new List<HandlerRegistration<T>>(4);
            private int _dispatchDepth;
            private bool _needsCompaction;

            public Route(TryDecode<T> decoder)
            {
                Decoder = decoder;
            }

            public TryDecode<T> Decoder { get; set; }
            public Type PayloadType => typeof(T);

            public void Add(HandlerRegistration<T> registration)
            {
                _handlers.Add(registration);
            }

            public void Remove(HandlerRegistration<T> registration)
            {
                if (_dispatchDepth == 0)
                {
                    _handlers.Remove(registration);
                    return;
                }

                /*
                 * 派发及嵌套派发期间只标记撤销，避免移动索引跳过其它消费者。
                 */
                registration.IsRemoved = true;
                _needsCompaction = true;
            }

            public void Dispatch(ISnapshotEnvelope envelope, in WorldStateSnapshot snap)
            {
                if (_handlers.Count == 0) return;

                if (Decoder == null) return;
                if (!Decoder(in snap, out var payload)) return;

                _dispatchDepth++;
                try
                {
                    for (int i = 0; i < _handlers.Count; i++)
                    {
                        var registration = _handlers[i];
                        if (registration.IsRemoved) continue;
                        try
                        {
                            registration.Handler(envelope, payload);
                        }
                        catch (Exception ex)
                        {
                            AbilityKit.Core.Logging.Log.Exception(ex);
                        }
                    }
                }
                finally
                {
                    _dispatchDepth--;
                    if (_dispatchDepth == 0 && _needsCompaction)
                    {
                        _handlers.RemoveAll(static entry => entry.IsRemoved);
                        _needsCompaction = false;
                    }
                }
            }
        }

        /// <summary>
        /// 一次订阅的独立标识，即使委托相等也不会混淆不同的注册。
        /// </summary>
        private sealed class HandlerRegistration<T>
        {
            public readonly Route<T> Route;
            public readonly Action<ISnapshotEnvelope, T> Handler;
            public bool IsRemoved;

            public HandlerRegistration(Route<T> route, Action<ISnapshotEnvelope, T> handler)
            {
                Route = route;
                Handler = handler;
            }
        }
    }
}

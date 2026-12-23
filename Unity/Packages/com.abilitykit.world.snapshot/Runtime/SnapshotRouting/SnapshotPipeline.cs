#nullable enable annotations

using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Lifetime;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 用于处理快照的类型化有序管线。
    ///
    /// 先注册 opCode 解码器，再添加一个或多个有序阶段。
    /// </summary>
    public sealed class SnapshotPipeline : IDisposable, ISnapshotDecoderRegistry, ISnapshotPipelineStageRegistry
    {
        private readonly object _ctx;
        private readonly ISnapshotDispatcher _dispatcher;
        private readonly Func<bool>? _canDispatch;
        private readonly Dictionary<int, IRoute> _routes = new Dictionary<int, IRoute>();
        private bool _disposed;

        /// <summary>
        /// 借用具体派发器并立即订阅其原始快照事件，处理时向各阶段传入指定上下文。
        /// </summary>
        public SnapshotPipeline(object ctx, FrameSnapshotDispatcher dispatcher)
            : this(ctx, (ISnapshotDispatcher)dispatcher, null)
        {
        }

        /// <summary>
        /// 借用外部派发接口并立即订阅其快照事件，不接管派发器生命周期。
        /// </summary>
        public SnapshotPipeline(object ctx, ISnapshotDispatcher dispatcher)
            : this(ctx, dispatcher, null)
        {
        }

        /// <summary>
        /// 借用派发器，并在解码前及每个阶段前同步检查宿主提供的有效性条件。
        /// </summary>
        /// <remarks>
        /// 条件可为空；非空时应为无副作用的状态查询，其异常向调用方传播。
        /// 管线不解释宿主的会话、绑定或代际语义，也不支持并发修改。
        /// </remarks>
        public SnapshotPipeline(object ctx, ISnapshotDispatcher dispatcher, Func<bool>? canDispatch)
        {
            _ctx = ctx;
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _canDispatch = canDispatch;
            _dispatcher.SnapshotReceived += OnSnapshot;
        }

        /// <summary>
        /// 先停止当前及后续派发，再解除事件订阅；允许重复释放，不释放派发器。
        /// 解除订阅抛出的异常只记录日志，释放后不能继续注册解码器或阶段。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _dispatcher.SnapshotReceived -= OnSnapshot;
            }
            catch (Exception ex)
            {
                AbilityKit.Core.Logging.Log.Exception(ex);
            }
        }

        /// <summary>
        /// 尝试将原始快照解码为阶段共用的载荷；返回假时跳过该快照的全部阶段。
        /// </summary>
        public delegate bool TryDecode<T>(in WorldStateSnapshot snap, out T value);

        void ISnapshotDecoderRegistry.RegisterDecoder<T>(int opCode, ISnapshotDecoderRegistry.TryDecode<T> decoder)
        {
            if (decoder == null) throw new ArgumentNullException(nameof(decoder));
            Register<T>(opCode, (in WorldStateSnapshot snap, out T value) => decoder(in snap, out value));
        }

        /// <summary>
        /// 设置管线独立的解码器；替换同类型解码器时保留已注册的阶段。
        /// </summary>
        /// <exception cref="InvalidOperationException">操作码已绑定到不同载荷类型。</exception>
        public void Register<T>(int opCode, TryDecode<T> decoder)
        {
            ThrowIfDisposed();
            if (decoder == null) throw new ArgumentNullException(nameof(decoder));

            if (_routes.TryGetValue(opCode, out var existing))
            {
                if (existing is Route<T> typed)
                {
                    typed.Decoder = decoder;
                    return;
                }

                throw new InvalidOperationException($"Pipeline route type mismatch: opCode={opCode} existing={existing.PayloadType.FullName} new={typeof(T).FullName}");
            }

            _routes[opCode] = new Route<T>(decoder);
        }

        /// <summary>
        /// 为已注册路由添加处理阶段，按 order 升序执行，同序阶段按注册顺序执行。
        /// </summary>
        /// <remarks>
        /// 阶段在快照事件所在的线程同步运行，各阶段异常分别记录；解码器异常向上传播。
        /// 每次派发捕获阶段视图；回调内退订立即生效，新增阶段从下一次或嵌套派发起可见。
        /// 阶段视图仅在注册或退订时重建，派发不复制列表。
        /// </remarks>
        /// <exception cref="InvalidOperationException">路由未注册或载荷类型不匹配。</exception>
        /// <returns>仅撤销本次注册的令牌，可重复释放。</returns>
        public IDisposable AddStage<T>(int opCode, int order, Action<object, ISnapshotEnvelope, T> handler)
        {
            ThrowIfDisposed();
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            if (!_routes.TryGetValue(opCode, out var raw))
            {
                throw new InvalidOperationException($"Pipeline route not registered: opCode={opCode} type={typeof(T).FullName}");
            }

            if (raw is not Route<T> route)
            {
                throw new InvalidOperationException($"Pipeline route type mismatch: opCode={opCode} expected={typeof(T).FullName} actual={raw.PayloadType.FullName}");
            }

            var stage = new Stage<T>(order, handler);
            route.Add(stage);
            return DisposableRegistration.Create(
                new StageRegistration<T>(route, stage),
                static registration => registration.Route.Remove(registration.Stage));
        }

        IDisposable ISnapshotPipelineStageRegistry.AddPipelineStage<T>(int opCode, int order, Action<object, ISnapshotEnvelope, T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return AddStage<T>(opCode, order, handler);
        }

        private void OnSnapshot(ISnapshotEnvelope envelope, WorldStateSnapshot snap)
        {
            if (CanDispatch && _routes.TryGetValue(snap.OpCode, out var route) && route != null)
            {
                route.Dispatch(this, envelope, in snap);
            }
        }

        private bool CanDispatch => !_disposed && (_canDispatch == null || _canDispatch());

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SnapshotPipeline));
        }

        /// <summary>
        /// 擦除载荷类型，供管线按操作码查找并运行对应阶段。
        /// </summary>
        private interface IRoute
        {
            Type PayloadType { get; }
            void Dispatch(SnapshotPipeline owner, ISnapshotEnvelope envelope, in WorldStateSnapshot snap);
        }

        /// <summary>
        /// 保存同一载荷类型的有序阶段，单次解码的结果由这些阶段复用。
        /// </summary>
        private sealed class Route<T> : IRoute
        {
            private Stage<T>[] _stages = Array.Empty<Stage<T>>();

            public Route(TryDecode<T> decoder)
            {
                Decoder = decoder;
            }

            public TryDecode<T> Decoder { get; set; }
            public Type PayloadType => typeof(T);

            public void Add(Stage<T> stage)
            {
                int idx = _stages.Length;
                for (int i = 0; i < _stages.Length; i++)
                {
                    if (stage.Order < _stages[i].Order)
                    {
                        idx = i;
                        break;
                    }
                }
                var updated = new Stage<T>[_stages.Length + 1];
                Array.Copy(_stages, 0, updated, 0, idx);
                updated[idx] = stage;
                Array.Copy(_stages, idx, updated, idx + 1, _stages.Length - idx);
                _stages = updated;
            }

            public void Remove(Stage<T> stage)
            {
                stage.IsRemoved = true;
                int idx = Array.IndexOf(_stages, stage);
                if (idx < 0) return;
                var updated = new Stage<T>[_stages.Length - 1];
                Array.Copy(_stages, 0, updated, 0, idx);
                Array.Copy(_stages, idx + 1, updated, idx, updated.Length - idx);
                _stages = updated;
            }

            public void Dispatch(SnapshotPipeline owner, ISnapshotEnvelope envelope, in WorldStateSnapshot snap)
            {
                var stages = _stages;
                if (stages.Length == 0) return;
                if (Decoder == null) return;
                if (!Decoder(in snap, out var payload)) return;

                for (int i = 0; i < stages.Length; i++)
                {
                    if (!owner.CanDispatch) return;
                    var stage = stages[i];
                    if (stage.IsRemoved) continue;
                    try
                    {
                        stage.Handler(owner._ctx, envelope, payload);
                    }
                    catch (Exception ex)
                    {
                        AbilityKit.Core.Logging.Log.Exception(ex);
                    }
                }
            }
        }

        /// <summary>
        /// 一次阶段注册的独立标识，相同顺序和委托不共享注册身份。
        /// </summary>
        private sealed class Stage<T>
        {
            public readonly int Order;
            public readonly Action<object, ISnapshotEnvelope, T> Handler;
            public bool IsRemoved;

            public Stage(int order, Action<object, ISnapshotEnvelope, T> handler)
            {
                Order = order;
                Handler = handler;
            }
        }

        /// <summary>
        /// 保存注销所需的路由和阶段身份，使同一个委托的不同注册互不影响。
        /// </summary>
        private readonly struct StageRegistration<T>
        {
            public readonly Route<T> Route;
            public readonly Stage<T> Stage;

            public StageRegistration(Route<T> route, Stage<T> stage)
            {
                Route = route;
                Stage = stage;
            }
        }
    }
}

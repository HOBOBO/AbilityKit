using System;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Game.View.Foundation;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 捕获表现订阅的来源与路由绑定；完整战斗上下文另校验既有代际，识别同实例重绑。
    /// 纯投影来源仅按其已有契约核对来源与分发器，不要求逻辑世界或网络会话。
    /// </summary>
    internal readonly struct BattleSnapshotBinding
    {
        private readonly IBattleGameplayPresentationSource _source;
        private readonly BattleContext _context;
        private readonly long _generation;

        internal BattleSnapshotBinding(IBattleGameplayPresentationSource source, FrameSnapshotDispatcher snapshots)
        {
            _source = source;
            _context = source as BattleContext;
            _generation = _context?.SnapshotRoutingGeneration ?? 0;
            Snapshots = snapshots;
        }

        internal FrameSnapshotDispatcher Snapshots { get; }

        internal bool IsCurrent => _source != null && Snapshots != null &&
            _source.TryGetFrameSnapshots(out var current) && ReferenceEquals(current, Snapshots) &&
            (_context == null || _context.IsCurrentSnapshotRouting(_generation, Snapshots));

        internal bool IsFor(IBattleGameplayPresentationSource source) =>
            ReferenceEquals(_source, source) && IsCurrent;
    }

    /// <summary>
    /// 持有一组战斗订阅；快照订阅在每次回调前核验捕获的绑定，清理时沿用逐项异常隔离。
    /// </summary>
    internal sealed class BattleSubscriptionGroup : IDisposable
    {
        private readonly SubscriptionGroup<IDisposable> _inner;

        /// <summary>
        /// 创建订阅容器，释放异常逐项记录而不阻断其余清理。
        /// </summary>
        public BattleSubscriptionGroup(int capacity = 4)
        {
            _inner = new SubscriptionGroup<IDisposable>(
                subscription => subscription.Dispose(),
                ex => Log.Exception(ex),
                capacity);
        }

        /// <summary>
        /// 接管订阅令牌的释放责任并返回原令牌。
        /// </summary>
        public T Add<T>(T subscription) where T : class, IDisposable
        {
            _inner.Add(subscription);
            return subscription;
        }

        /// <summary>
        /// 沿原类型化路由注册并持有令牌；绑定失效后立即停止消费，无须等待下一次 Tick 退订。
        /// </summary>
        internal IDisposable Subscribe<T>(in BattleSnapshotBinding binding, int opCode,
            Action<ISnapshotEnvelope, T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var captured = binding;
            return Add(captured.Snapshots.Subscribe<T>(opCode, (envelope, value) =>
            {
                if (captured.IsCurrent) handler(envelope, value);
            }));
        }

        /// <summary>
        /// 释放当前令牌，保留容器供后续绑定复用。
        /// </summary>
        public void Clear()
        {
            _inner.Clear();
        }

        /// <summary>
        /// 释放持有的全部订阅。
        /// </summary>
        public void Dispose()
        {
            _inner.Dispose();
        }
    }

    /// <summary>
    /// 向纯玩法投影提供当前绑定的分发接口，统一保护类型化订阅与原始快照事件。
    /// 仅持有本作用域的订阅，不释放来源分发器，也不改变其解码与派发顺序。
    /// </summary>
    internal sealed class BattleSnapshotSubscriptionScope : ISnapshotDispatcher, IDisposable
    {
        private readonly FrameSnapshotDispatcher _snapshots;
        private BattleSnapshotBinding _binding;
        private bool _activated;
        private readonly BattleSubscriptionGroup _subscriptions = new BattleSubscriptionGroup();
        private Action<ISnapshotEnvelope, WorldStateSnapshot> _rawHandlers;
        private Delegate[] _rawInvocations = Array.Empty<Delegate>();
        private bool _disposed;

        internal BattleSnapshotSubscriptionScope(in BattleSnapshotBinding binding)
            : this(binding.Snapshots)
        {
            try
            {
                Activate(in binding);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// 先准备装配所需订阅；绑定发布前不调用消费者，也不提前捕获上下文代际。
        /// </summary>
        internal BattleSnapshotSubscriptionScope(FrameSnapshotDispatcher snapshots)
        {
            _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
            _snapshots.SnapshotReceived += OnSnapshot;
        }

        /// <summary>
        /// 查询作用域是否仍处于激活的本代，供管线在各阶段之间复核。
        /// </summary>
        internal bool IsCurrent => !_disposed && _binding.IsCurrent;

        /// <summary>
        /// 装配完成后固定本次绑定；作用域不能重新激活为下一代，退役后须重新创建。
        /// </summary>
        internal void Activate(in BattleSnapshotBinding binding)
        {
            ThrowIfDisposed();
            if (_activated) throw new InvalidOperationException("Snapshot scope is already activated.");
            if (!ReferenceEquals(binding.Snapshots, _snapshots) || !binding.IsCurrent)
                throw new InvalidOperationException("Snapshot scope requires its current routing binding.");
            _binding = binding;
            _activated = true;
        }

        /// <summary>
        /// 保留原始事件的注册顺序和异常传播；每个回调执行前独立检查绑定。
        /// </summary>
        public event Action<ISnapshotEnvelope, WorldStateSnapshot> SnapshotReceived
        {
            add
            {
                ThrowIfDisposed();
                _rawHandlers += value;
                _rawInvocations = _rawHandlers?.GetInvocationList() ?? Array.Empty<Delegate>();
            }
            remove
            {
                _rawHandlers -= value;
                _rawInvocations = _rawHandlers?.GetInvocationList() ?? Array.Empty<Delegate>();
            }
        }

        /// <summary>
        /// 沿用来源路由的解码器注册契约，不维护第二套路由表。
        /// </summary>
        public void RegisterDecoder<T>(int opCode, ISnapshotDecoderRegistry.TryDecode<T> decoder)
        {
            ThrowIfDisposed();
            ((ISnapshotDecoderRegistry)_snapshots).RegisterDecoder(opCode, decoder);
        }

        /// <summary>
        /// 持有并返回独立订阅令牌；退役或释放后停止调用消费者。
        /// </summary>
        public IDisposable Subscribe<T>(int opCode, Action<ISnapshotEnvelope, T> handler)
        {
            ThrowIfDisposed();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return _subscriptions.Add(_snapshots.Subscribe<T>(opCode, (envelope, value) =>
            {
                if (IsCurrent) handler(envelope, value);
            }));
        }

        /// <summary>
        /// 先禁止回调，再解除本作用域的全部订阅；允许重复释放。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _snapshots.SnapshotReceived -= OnSnapshot;
            _rawHandlers = null;
            _rawInvocations = Array.Empty<Delegate>();
            _subscriptions.Clear();
        }

        private void OnSnapshot(ISnapshotEnvelope envelope, WorldStateSnapshot snapshot)
        {
            var invocations = _rawInvocations;
            foreach (var callback in invocations)
            {
                if (!IsCurrent) return;
                ((Action<ISnapshotEnvelope, WorldStateSnapshot>)callback)(envelope, snapshot);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BattleSnapshotSubscriptionScope));
        }
    }
}

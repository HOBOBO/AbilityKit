using System;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;

namespace AbilityKit.Game.Flow.Battle.ViewEvents.Snapshot
{
    /// <summary>
    /// 将当前绑定的快照转交表现事件消费者；构造失败时撤销已安装的订阅。
    /// </summary>
    public sealed class BattleSnapshotViewAdapter : IDisposable
    {
        private readonly FrameSnapshotDispatcher _snapshots;
        private readonly IBattleViewEventSink _sink;
        private readonly Func<bool> _isCurrent;
        private readonly BattleSubscriptionGroup _subscriptions = new BattleSubscriptionGroup(6);
        private bool _disposed;

        /// <summary>
        /// 安装所需快照订阅；绑定守卫在每次消费前检查，任一订阅失败均向宿主报告。
        /// </summary>
        public BattleSnapshotViewAdapter(
            FrameSnapshotDispatcher snapshots,
            IBattleViewEventSink sink,
            Func<bool> isCurrent = null)
        {
            _snapshots = snapshots;
            _sink = sink;
            _isCurrent = isCurrent;

            try { SubscribeSnapshots(); }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void SubscribeSnapshots()
        {
            if (_snapshots == null || _sink == null) return;

            Subscribe<BattleEnterGameSnapshot>(MobaOpCodes.Snapshot.EnterGame, _sink.OnEnterGameSnapshot);
            Subscribe<ActorTransformData[]>(MobaOpCodes.Snapshot.ActorTransform, _sink.OnActorTransformSnapshot);
            Subscribe<ProjectileEventData[]>(MobaOpCodes.Snapshot.ProjectileEvent, _sink.OnProjectileEventSnapshot);
            Subscribe<AreaEventData[]>(MobaOpCodes.Snapshot.AreaEvent, _sink.OnAreaEventSnapshot);
            Subscribe<DamageEventData[]>(MobaOpCodes.Snapshot.DamageEvent, _sink.OnDamageEventSnapshot);
            Subscribe<PresentationCueData[]>(PresentationCueSnapshotRoute.OpCode,
                (packet, entries) => _sink.ApplyPresentationCues(entries,
                    packet is FramePacket frame ? frame.Frame.Value : 0));
        }

        private void Subscribe<T>(int opcode, Action<ISnapshotEnvelope, T> handler)
        {
            _subscriptions.Add(_snapshots.Subscribe<T>(opcode,
                (packet, entries) =>
                {
                    if (IsCurrent()) handler(packet, entries);
                }));
        }

        private bool IsCurrent() => !_disposed && (_isCurrent == null || _isCurrent());

        /// <summary>
        /// 先停止消费再释放本适配器的订阅；可重复释放，不拥有来源分发器。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _subscriptions.Clear();
        }
    }
}

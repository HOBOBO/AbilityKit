using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 消费当前路由绑定的角色及校验快照；路由退役后停止写入表现上下文。
    /// </summary>
    public sealed class BattleSyncFeature : IGamePhaseFeature
    {
        private BattleContext _ctx;
        private BattleSnapshotBinding _snapshotBinding;

        private readonly BattleSubscriptionGroup _subscriptions = new BattleSubscriptionGroup(3);

        /// <summary>
        /// 绑定当前战斗上下文，并尝试安装快照订阅。
        /// </summary>
        public void OnAttach(in GamePhaseContext ctx)
        {
            _ctx = ctx.RequireFeature<BattleContext>(nameof(BattleSyncFeature));

            EnsureSnapshotSubscription();
            if (_snapshotBinding.Snapshots == null)
                Log.Warning("[BattleSyncFeature] FrameSnapshots is null");

            if (_ctx != null)
            {
                _ctx.RuntimeWorldId = default;
                _ctx.HasRuntimeWorldId = false;
            }
        }

        /// <summary>
        /// 释放全部订阅及当前世界标记。
        /// </summary>
        public void OnDetach(in GamePhaseContext ctx)
        {
            _subscriptions.Clear();
            _snapshotBinding = default;

            if (_ctx != null)
            {
                _ctx.RuntimeWorldId = default;
                _ctx.HasRuntimeWorldId = false;
            }

            _ctx = null;
        }

        /// <summary>
        /// 在路由引用或绑定代际变化后重建订阅。
        /// </summary>
        public void Tick(in GamePhaseContext ctx, float deltaTime)
        {
            EnsureSnapshotSubscription();
        }

        private void EnsureSnapshotSubscription()
        {
            var snapshots = _ctx != null && _ctx.TryGetFrameSnapshots(out var current)
                ? current
                : null;
            if (_snapshotBinding.IsFor(_ctx) || (snapshots == null && _snapshotBinding.Snapshots == null)) return;
            _subscriptions.Clear();
            if (_snapshotBinding.Snapshots != null && _ctx != null)
            {
                _ctx.RuntimeWorldId = default;
                _ctx.HasRuntimeWorldId = false;
            }
            _snapshotBinding = default;
            if (snapshots == null) return;
            var binding = new BattleSnapshotBinding(_ctx, snapshots);
            try
            {
                SubscribeSnapshots(in binding);
                _snapshotBinding = binding;
            }
            catch
            {
                _subscriptions.Clear();
                throw;
            }
        }

        private void SubscribeSnapshots(in BattleSnapshotBinding binding)
        {
            /*
             * 当前正式路由装配提供全部所需通道；任一缺失都撤销本轮订阅，不缓存部分成功。
             * Actor 出生与退场统一由 Battle 注册表的命令处理器消费，此处只负责动作、姿态与校验。
             */
            _subscriptions.Subscribe<CharacterActionData[]>(in binding,
                CharacterActionSnapshotRoute.OpCode,
                (_, entries) => BattleSnapshotEntityApplier.ApplyCharacterActions(_ctx, entries));

            if (_ctx == null || !_ctx.EnableRemoteInterpolation)
            {
                _subscriptions.Subscribe<ActorTransformData[]>(in binding,
                    MobaOpCodes.Snapshot.ActorTransform,
                    OnActorTransformSnapshot);
            }

            _subscriptions.Subscribe<StateHashData>(in binding,
                MobaOpCodes.Snapshot.StateHash,
                OnStateHashSnapshot);
        }

        private void OnStateHashSnapshot(ISnapshotEnvelope packet, StateHashData snap)
        {
            var binding = _snapshotBinding;
            var context = _ctx;
            BattleSnapshotEntityApplier.ApplyStateHash(_ctx, snap);

            if (_ctx != null)
            {
                _ctx.RuntimeWorldId = packet.WorldId;
                _ctx.HasRuntimeWorldId = true;
            }

            var target = _ctx?.PredictionReconcileTarget;
            if (target != null)
            {
                target.OnAuthoritativeStateHash(
                    packet.WorldId,
                    new FrameIndex(snap.FrameIndex),
                    new AbilityKit.Ability.FrameSync.Rollback.WorldStateHash(snap.StateHash));
            }

            if (binding.IsFor(_ctx)) context.NotifyStateHashSnapshot(snap.FrameIndex, snap.StateHash);
        }

        private void OnActorTransformSnapshot(ISnapshotEnvelope packet, ActorTransformData[] entries)
        {
            if (_ctx != null)
            {
                _ctx.RuntimeWorldId = packet.WorldId;
                _ctx.HasRuntimeWorldId = true;
            }

            BattleSnapshotEntityApplier.ApplyTransform(_ctx, entries, logContext: "BattleSyncFeature");
        }

    }
}

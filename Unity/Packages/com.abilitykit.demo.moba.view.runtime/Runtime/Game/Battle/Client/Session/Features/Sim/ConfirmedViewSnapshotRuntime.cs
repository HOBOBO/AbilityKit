using System;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 装配确认帧侧的表现快照路由；命令、raw 管线和直接投影共同受本次绑定约束。
    /// </summary>
    internal sealed class ConfirmedViewSnapshotRuntime : IDisposable
    {
        private readonly BattleContext _ctx;
        private long _contextBindingGeneration;
        private readonly BattleSnapshotSubscriptionScope _scope;

        public FrameSnapshotDispatcher Snapshots { get; private set; }
        public SnapshotPipeline Pipeline { get; private set; }
        public SnapshotCmdHandler CmdHandler { get; private set; }

        private ConfirmedViewSnapshotRuntime(
            BattleContext ctx,
            FrameSnapshotDispatcher snapshots)
        {
            _ctx = ctx;
            Snapshots = snapshots;
            _scope = new BattleSnapshotSubscriptionScope(snapshots);
        }

        /// <summary>
        /// 先准备完整订阅再绑定激活；装配失败撤销本实例的资源，不接管外部上下文。
        /// </summary>
        public static ConfirmedViewSnapshotRuntime Create(BattleContext ctx)
        {
            if (ctx == null) return null;

            var runtime = new ConfirmedViewSnapshotRuntime(
                ctx, new FrameSnapshotDispatcher());
            try
            {
                runtime.Pipeline = new SnapshotPipeline(ctx, runtime._scope, () => runtime._scope.IsCurrent);
                runtime.CmdHandler = new SnapshotCmdHandler(ctx, runtime._scope);
                AbilityKit.Game.Flow.Snapshot.BattleSnapshotRegistry.RegisterAll(
                    runtime._scope, runtime.Pipeline, runtime.Pipeline, runtime.CmdHandler);
                AbilityKit.Game.Flow.Snapshot.SharedSnapshotRegistry.RegisterAll(
                    runtime._scope, runtime.Pipeline, runtime.Pipeline, runtime.CmdHandler);
                runtime.Subscribe(ctx);

                /*
                 * 所有订阅准备成功后才发布绑定，再捕获本代；失败时不会遗留半套订阅。
                 */
                runtime._contextBindingGeneration = ctx.BindSnapshotRouting(
                    runtime.Snapshots, runtime.Pipeline, runtime.CmdHandler);
                var binding = new BattleSnapshotBinding(ctx, runtime.Snapshots);
                runtime._scope.Activate(in binding);
                return runtime;
            }
            catch
            {
                runtime.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 撤销本代绑定和订阅，重复释放或旧宿主清理不会清除后继绑定。
        /// </summary>
        public void Dispose()
        {
            _ctx?.ClearSnapshotRouting(
                _contextBindingGeneration,
                Snapshots);

            _scope.Dispose();

            CmdHandler?.Dispose();
            CmdHandler = null;

            Pipeline?.Dispose();
            Pipeline = null;

            Snapshots?.Dispose();
            Snapshots = null;
        }

        private void Subscribe(BattleContext ctx)
        {
            if (Snapshots == null || ctx == null) return;

            _scope.Subscribe<ActorTransformData[]>(
                MobaOpCodes.Snapshot.ActorTransform,
                (packet, entries) => BattleSnapshotEntityApplier.ApplyTransform(ctx, entries));
            _scope.Subscribe<StateHashData>(
                MobaOpCodes.Snapshot.StateHash,
                (packet, snap) => BattleSnapshotEntityApplier.ApplyStateHash(ctx, snap));
            /*
             * 出生与退场仅由 Battle 注册表的命令处理器消费，避免再次覆盖姿态或删除回调中新建的同号实体。
             */
        }
    }
}

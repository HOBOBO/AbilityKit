using System;
using AbilityKit.Ability.Host;
using AbilityKit.Game.Battle;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Runtime;

namespace AbilityKit.Game.Flow
{
    internal sealed class BattleSessionConnectionRuntime
    {
        private readonly IBattleSessionTransportFactory _transportFactory;
        private readonly IBattleLogicSessionRegistry _sessionRegistry;
        private readonly NetworkConditionController _networkCondition;
        private readonly InputSubmissionDiagnosticsBinding _inputDiagnostics;

        internal BattleSessionConnectionRuntime(
            IBattleSessionTransportFactory transportFactory,
            IBattleLogicSessionRegistry sessionRegistry,
            NetworkConditionController networkCondition,
            InputSubmissionDiagnosticsBinding inputDiagnostics)
        {
            _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
            _sessionRegistry = sessionRegistry ?? throw new ArgumentNullException(nameof(sessionRegistry));
            _networkCondition = networkCondition ?? throw new ArgumentNullException(nameof(networkCondition));
            _inputDiagnostics = inputDiagnostics ?? throw new ArgumentNullException(nameof(inputDiagnostics));
        }

        internal BattleLogicSession Start(BattleStartPlan plan, BattleLogicSessionOptions options,
            IDispatcher callbackDispatcher, IDispatcher ioDispatcher, MobaSettledFrameSession settledFrames = null)
        {
            if (plan.HostMode != BattleHostMode.GatewayRemote || !plan.Gateway.UseGatewayTransport)
                return _sessionRegistry.Start(options);

            if (!uint.TryParse(plan.World.PlayerId, out var playerId))
                throw new InvalidOperationException(
                    $"GatewayRemote requires numeric PlayerId. playerId='{plan.World.PlayerId}'");

            var roomId = plan.Gateway.NumericRoomId;
            if (roomId == 0 && !ulong.TryParse(plan.World.WorldId, out roomId))
                throw new InvalidOperationException(
                    $"GatewayRemote requires numeric WorldId(roomId). worldId='{plan.World.WorldId}'");

            if (!MobaBattleSyncModePolicy.TryValidateCombination(
                    plan.HostMode,
                    plan.Sync.SyncMode,
                    plan.Gateway.UseGatewayTransport,
                    out var syncModeError))
            {
                throw new InvalidOperationException(syncModeError);
            }

            var transport = _transportFactory.CreateGatewayRemoteTransport(
                plan, playerId, roomId, callbackDispatcher, ioDispatcher, settledFrames);
            var attached = false;
            try
            {
                if (transport is NetworkTransport networkTransport)
                {
#if UNITY_EDITOR
                    attached = _networkCondition.AttachForDiagnostics(networkTransport.Connection, $"MOBA 战斗 · 玩家 {playerId}");
#else
                    attached = _networkCondition.Attach(networkTransport.Connection);
#endif
                    _inputDiagnostics.Bind(networkTransport, plan.World.WorldId);
                }

            }
            catch
            {
                if (attached) _networkCondition.Detach();
                (transport as IDisposable)?.Dispose();
                throw;
            }

            try
            {
                return _sessionRegistry.Start(options, remoteTransport: transport);
            }
            catch
            {
                if (attached) _networkCondition.Detach();
                throw;
            }
        }
    }
}

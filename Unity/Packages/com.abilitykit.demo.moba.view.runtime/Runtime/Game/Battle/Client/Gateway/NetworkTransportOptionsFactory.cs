using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Network.Battle.Config;
using AbilityKit.Network.Client;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Room;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Requests;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba.Generated.GatewayFrameSync;
using AbilityKit.Protocol.Room;

namespace AbilityKit.Game.Battle
{
    public sealed class NetworkTransportOptionsFactoryOptions
    {
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; }
        public Func<ITransport>? TransportFactory { get; set; }
        public NetworkIdCodec IdCodec { get; set; } = NetworkIdCodec.Numeric;
        public ulong RoomId { get; set; }
        public string SessionToken { get; set; } = string.Empty;
        public string BattleId { get; set; } = string.Empty;
        public string PublicRoomId { get; set; } = string.Empty;
        public bool UseFrameSyncInput { get; set; }
        public int FrameSyncTickRate { get; set; } = 30;
        public bool UseFixedBaselineStateSync { get; set; }
        /// <summary>
        /// 仅在固定基线状态同步且双方已部署时启用，其余模式保留原入口。
        /// </summary>
        public bool UseScopedStateSyncInput { get; set; }
        /// <summary>
        /// 显式选择技能恢复订阅；仅声明接收能力，领域准入另行检查。
        /// </summary>
        public bool UseStateSyncSkillRecovery { get; set; }
        public ulong ScopedInputWorldId { get; set; }
        public uint ScopedInputPlayerId { get; set; }
        public Func<string>? GetReliableEventEpoch { get; set; }
        public Func<long>? GetReliableEventLastAcknowledgedSequence { get; set; }
    }

    /// <summary>
    /// Builds <see cref="NetworkTransportOptions"/> for the MOBA demo. The shared room-gateway
    /// protocol prefill (gateway/session/protocol preset) comes from
    /// <see cref="MultiplayerClientSession.BuildBattleOptions"/> — the same assembly step the shooter
    /// and console demos use — so all three converge on one protocol-setup source of truth. Only the
    /// MOBA-specific callbacks (framesync/statesync input, snapshot+frame deserializers, reliable-event
    /// cursor) are added here. The shared host builds MOBA's transport with dual dispatchers;
    /// the battle session owns the returned transport.
    /// </summary>
    public static class NetworkTransportOptionsFactory
    {
        private const int FrameAlreadyProcessed = 3;
        private const int FrameTooFarAhead = 4;
        private const int MaxFutureLeadFrames = 120;

        public static NetworkTransportOptions Create(NetworkTransportOptionsFactoryOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            var host = options.Host;
            var port = options.Port;
            var transportFactory = options.TransportFactory;
            var idCodec = options.IdCodec ?? throw new ArgumentException("Network ID codec is required.", nameof(options));
            var roomId = options.RoomId;
            var sessionToken = options.SessionToken;
            var battleId = options.BattleId;
            var publicRoomId = options.PublicRoomId;
            var useFrameSyncInput = options.UseFrameSyncInput;
            var useFixedBaseline = !useFrameSyncInput && options.UseFixedBaselineStateSync;
            var scopedGeneration = useFixedBaseline && options.UseScopedStateSyncInput ? Guid.NewGuid() : Guid.Empty;
            var scopedWorldId = options.ScopedInputWorldId;
            var scopedPlayerId = options.ScopedInputPlayerId;
            var getReliableEventEpoch = options.GetReliableEventEpoch;
            var getReliableEventLastAcknowledgedSequence = options.GetReliableEventLastAcknowledgedSequence;
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("Host is required.", nameof(host));
            if (port <= 0) throw new ArgumentOutOfRangeException(nameof(port));
            if (transportFactory == null) throw new ArgumentNullException(nameof(transportFactory));
            if (string.IsNullOrWhiteSpace(battleId))
            {
                throw new ArgumentException("Battle id is required for authoritative input submission.", nameof(battleId));
            }

            // Shared prefill (gateway address + session identity + room-gateway protocol preset) via the
            // same static assembly step the other demos use — see MultiplayerClientSession.BuildBattleOptions.
            var session = new MultiplayerRoomSessionResult(
                sessionToken, publicRoomId, battleId, roomId, playerId: 0u, roomSnapshot: default, subscribed: false);

            var transportOptions = MultiplayerClientSession.BuildBattleOptions(
                in session,
                host,
                port,
                battleTransportFactory: transportFactory,
                configureBattle: (config, s) =>
                {
                    config.WithResponseEnvelopeCodec(TcpGatewayRequestResponseEnvelopeCodec.Instance);
                    if (useFixedBaseline)
                        config.UseFixedBaselineStateSyncSubscription();
                    if (useFrameSyncInput)
                    {
                        config
                            .WithInputOpCode(OpCodes.SubmitFrameInput)
                            .WithInputSerializer(
                            serializeSubmitInput: requestObj =>
                            {
                                if (requestObj is not SequencedInput sequenced) return default;
                                var req = sequenced.Request;
                                var frameWire = new WireSubmitFrameInputReq(
                                    s.NumericRoomId,
                                    idCodec.Encode(req.WorldId),
                                    idCodec.Encode(req.Input.Player),
                                    req.Input.Frame.Value,
                                    req.Input.OpCode,
                                    req.Input.Payload ?? Array.Empty<byte>());
                                return WireCustomBinary.Serialize(in frameWire);
                            },
                            deserializeSubmitInputResponse: payload =>
                            {
                                var frameWire = WireCustomBinary.DeserializeSubmitFrameInputRes(payload);
                                var retryAtAuthoritativeFrame = !frameWire.Accepted &&
                                    (frameWire.ReasonCode == FrameAlreadyProcessed || frameWire.ReasonCode == FrameTooFarAhead);
                                return new NetworkSubmitInputResponse(
                                    frameWire.Accepted, frameWire.ServerFrame, frameWire.ReasonCode,
                                    retryAtAuthoritativeFrame, $"FrameInputReason({frameWire.ReasonCode})");
                            });
                    }
                    else
                    {
                        // StateSync treats ShouldResync as a full-state recovery signal, not as an
                        // authoritative-frame retry request. Engine-level input retry stays disabled here.
                        config.UseRoomGatewayStateSyncInput(
                            s.BattleId,
                            idCodec.Encode,
                            idCodec.Encode);
                        if (scopedGeneration != Guid.Empty)
                            config.UseScopedStateSyncInput(scopedWorldId, scopedPlayerId, scopedGeneration,
                                receivesMovementProof: !options.UseStateSyncSkillRecovery, receivesSkillRecovery: options.UseStateSyncSkillRecovery);
                    }

                    config
                        .WithSnapshotDeserializer(payload =>
                        {
                            var wire = WireRoomGatewayBinary.Deserialize<WireStateSyncSnapshotPush>(payload);
                            if (wire.SchemaVersion == WireStateSyncSkillRecoveryPayload.SchemaVersion)
                            {
                                if (scopedGeneration == Guid.Empty || !options.UseStateSyncSkillRecovery) return null;
                                var skills = WireStateSyncSkillRecoveryCodec.Decode(wire.Payload);
                                return GatewayStateSyncSnapshotMapper.MapScoped(in wire, in skills, scopedGeneration,
                                    scopedWorldId, scopedPlayerId);
                            }
                            if (wire.SchemaVersion == WireStateSyncCollisionMovementPayload.SchemaVersion)
                            {
                                if (scopedGeneration == Guid.Empty) return null;
                                var collision = WireStateSyncCollisionMovementCodec.Decode(wire.Payload);
                                return GatewayStateSyncSnapshotMapper.MapScoped(in wire, in collision, scopedGeneration,
                                    scopedWorldId, scopedPlayerId);
                            }
                            if (wire.SchemaVersion == WireStateSyncMovementPayload.SchemaVersion)
                            {
                                if (scopedGeneration == Guid.Empty || wire.Payload == null || wire.Payload.Length == 0)
                                    return null;
                                var scoped = WireRoomGatewayBinary.Deserialize<WireStateSyncMovementPayload>(wire.Payload.AsSpan());
                                return GatewayStateSyncSnapshotMapper.MapScoped(in wire, in scoped, scopedGeneration,
                                    scopedWorldId, scopedPlayerId);
                            }
                            if ((wire.SchemaVersion == FixedBaselineStateSyncProtocol.SchemaVersion) != useFixedBaseline)
                                return null;
                            return GatewayRoomClient.ToGatewaySnapshot(in wire);
                        })
                        .WithReliableEventCursor(getReliableEventEpoch, getReliableEventLastAcknowledgedSequence);
                });

            if (useFrameSyncInput && options.FrameSyncTickRate > 0)
            {
                var tickRate = options.FrameSyncTickRate;
                transportOptions.ResolveSubmitInputRetryFrameLead = (response, roundTrip) =>
                    ResolveFrameSyncRetryLead(response.ReasonCode, roundTrip, tickRate, transportOptions.SubmitInputRetryFrameLead);
            }
            return transportOptions;
        }

        private static int ResolveFrameSyncRetryLead(int reasonCode, TimeSpan roundTrip, int tickRate, int baseLead)
        {
            var minimum = Math.Max(1, Math.Min(baseLead, MaxFutureLeadFrames));
            if (reasonCode != FrameAlreadyProcessed) return minimum;

            /*
             * 服务端帧号在第一次请求到达时采样。第一次回程加第二次去程近似一个往返；
             * 保留原有提前帧作为余量，且不超过服务端输入窗口。
             */
            var flightFrames = Math.Ceiling(Math.Max(0d, roundTrip.TotalSeconds) * tickRate);
            return (int)Math.Min(MaxFutureLeadFrames, minimum + flightFrames);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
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
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using MobaOpCodes = AbilityKit.Protocol.Moba.MobaOpCodes;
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
        internal MobaFrameInputTiming FrameInputTiming { get; set; }
        public bool UseFixedBaselineStateSync { get; set; }
        /// <summary>
        /// 仅在固定基线状态同步且双方已部署时启用，其余模式保留原入口。
        /// </summary>
        public bool UseScopedStateSyncInput { get; set; }
        /// <summary>
        /// 显式选择技能恢复订阅；仅声明接收能力，领域准入另行检查。
        /// </summary>
        public bool UseStateSyncSkillRecovery { get; set; }
        /// <summary>
        /// 仅对启用独立输入代际的 v4 技能恢复连接要求批输入协议协商。
        /// </summary>
        public bool UseStateSyncInputBatch { get; set; }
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
                                var moveOrder = 0UL;
                                if (requestObj is OrderedMove move)
                                {
                                    moveOrder = move.Order;
                                    requestObj = move.Input;
                                }
                                if (requestObj is not SequencedInput sequenced) return default;
                                var req = sequenced.Request;
                                var frameWire = new WireSubmitFrameInputReq(
                                    s.NumericRoomId,
                                    idCodec.Encode(req.WorldId),
                                    idCodec.Encode(req.Input.Player),
                                    req.Input.Frame.Value,
                                    req.Input.OpCode,
                                    req.Input.Payload ?? Array.Empty<byte>());
                                return WireCustomBinary.Serialize(in frameWire, moveOrder);
                            },
                            deserializeSubmitInputResponse: payload =>
                            {
                                var frameWire = WireCustomBinary.DeserializeSubmitFrameInputRes(payload);
                                var retryAtAuthoritativeFrame = !frameWire.Accepted &&
                                    (frameWire.ReasonCode == MobaFrameInputSubmitStatus.FrameAlreadyProcessed ||
                                        frameWire.ReasonCode == MobaFrameInputSubmitStatus.FrameTooFarAhead);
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
                            var currentGeneration = config.StateSyncInputGeneration;
                            if (wire.SchemaVersion == WireStateSyncSkillRecoveryPayload.SchemaVersion)
                            {
                                if (scopedGeneration == Guid.Empty || !options.UseStateSyncSkillRecovery) return null;
                                var skills = WireStateSyncSkillRecoveryCodec.Decode(wire.Payload);
                                return GatewayStateSyncSnapshotMapper.MapScoped(in wire, in skills, currentGeneration,
                                    scopedWorldId, scopedPlayerId);
                            }
                            if (wire.SchemaVersion == WireStateSyncCollisionMovementPayload.SchemaVersion)
                            {
                                if (scopedGeneration == Guid.Empty) return null;
                                var collision = WireStateSyncCollisionMovementCodec.Decode(wire.Payload);
                                return GatewayStateSyncSnapshotMapper.MapScoped(in wire, in collision, currentGeneration,
                                    scopedWorldId, scopedPlayerId);
                            }
                            if (wire.SchemaVersion == WireStateSyncMovementPayload.SchemaVersion)
                            {
                                if (scopedGeneration == Guid.Empty || wire.Payload == null || wire.Payload.Length == 0)
                                    return null;
                                var scoped = WireRoomGatewayBinary.Deserialize<WireStateSyncMovementPayload>(wire.Payload.AsSpan());
                                return GatewayStateSyncSnapshotMapper.MapScoped(in wire, in scoped, currentGeneration,
                                    scopedWorldId, scopedPlayerId);
                            }
                            if ((wire.SchemaVersion == FixedBaselineStateSyncProtocol.SchemaVersion) != useFixedBaseline)
                                return null;
                            return GatewayRoomClient.ToGatewaySnapshot(in wire);
                        })
                        .WithReliableEventCursor(getReliableEventEpoch, getReliableEventLastAcknowledgedSequence);
                });

            if (useFrameSyncInput)
            {
                BindMovementOrdering(transportOptions);
                if (options.FrameInputTiming is { } timing)
                    transportOptions.ObserveSubmitInputAttempt = (request, attempt) =>
                    {
                        var unpacked = request is OrderedMove move ? move.Input : request;
                        if (unpacked is SequencedInput input)
                            timing.Observe(input.Request.Input.Frame.Value, attempt);
                    };
            }
            if (useFrameSyncInput && options.FrameSyncTickRate > 0)
            {
                var tickRate = options.FrameSyncTickRate;
                transportOptions.ResolveSubmitInputRetryFrameLead = (response, roundTrip) =>
                    ResolveFrameSyncRetryLead(response.ReasonCode, roundTrip, tickRate, transportOptions.SubmitInputRetryFrameLead);
            }
            else if (options.UseStateSyncInputBatch)
            {
                if (scopedGeneration == Guid.Empty || !options.UseStateSyncSkillRecovery)
                    throw new ArgumentException("批输入需要独立输入代际和技能恢复订阅。", nameof(options));
                transportOptions.OpNegotiateProtocol = 1;
                transportOptions.SerializeProtocolAdvertisement = () => new ArraySegment<byte>(
                    ProtocolCatalogAdvertisementCodec.Encode(ProtocolCatalogAdvertisement.FromCatalogs(BuiltInProtocolCatalogs.All)));
                transportOptions.ValidateProtocolAdvertisement = ValidateBatchProtocol;
            }
            return transportOptions;
        }

        private static void ValidateBatchProtocol(ArraySegment<byte> payload)
        {
            if (!ProtocolCatalogAdvertisementCodec.TryDecode(payload.AsSpan(), out var remote, out var error))
                throw new InvalidOperationException("无法解析战斗协议目录：" + error);
            if (!BuiltInProtocolCatalogs.CreateRegistry().TryNegotiateAdvertisement(remote!, out var result) ||
                !result!.Catalogs.TryGetValue(AbilityKit.Protocol.Moba.MobaProtocolDecoderModule.CatalogId, out var moba) ||
                !moba.SelectedSchemaVersions.TryGetValue("skill-recovery-execution-movement.push", out var recovery) || recovery != 4 ||
                !moba.SelectedSchemaVersions.TryGetValue("state-input-batch.request", out var request) || request != 1 ||
                !moba.SelectedSchemaVersions.TryGetValue("state-input-batch.response", out var response) || response != 1)
                throw new InvalidOperationException("战斗连接未协商到 v4 恢复与批输入请求、响应能力。");
        }

        private static int _moveSequence;

        private sealed class MovementLane
        {
            public int OriginFrame;
            public byte[] Direction;
            public ulong Intent;
        }

        private sealed class OrderedMove
        {
            public readonly SequencedInput Input;
            public readonly MovementLane Lane;
            public readonly ulong Order;
            public readonly ulong Intent;

            public OrderedMove(SequencedInput input, MovementLane lane, ulong order, ulong intent)
            {
                Input = input;
                Lane = lane;
                Order = order;
                Intent = intent;
            }
        }

        /// <summary>
        /// 连续方向输入的重投保留签发顺序。同方向心跳不取消重投；后续方向或停步会使旧意图失效。
        /// </summary>
        private static void BindMovementOrdering(NetworkTransportOptions options)
        {
            var lanes = new Dictionary<(WorldId, PlayerId), MovementLane>();
            var prepare = options.PrepareSubmitInput;
            var rewrite = options.RewriteSubmitInputFrame;
            options.PrepareSubmitInput = request =>
            {
                var prepared = prepare(request);
                if (prepared is not SequencedInput input || input.Request.Input.OpCode != MobaOpCodes.Input.Move)
                    return prepared;
                var command = input.Request.Input;
                var key = (input.Request.WorldId, command.Player);
                lock (lanes)
                {
                    if (!lanes.TryGetValue(key, out var lane))
                        lanes.Add(key, lane = new MovementLane());
                    lane.OriginFrame = Math.Max(lane.OriginFrame, command.Frame.Value);
                    var order = ((ulong)(uint)lane.OriginFrame << 32) | unchecked((uint)Interlocked.Increment(ref _moveSequence));
                    var direction = command.Payload ?? Array.Empty<byte>();
                    if (lane.Direction == null || !direction.AsSpan().SequenceEqual(lane.Direction))
                    {
                        lane.Direction = (byte[])direction.Clone();
                        lane.Intent = order;
                    }
                    return new OrderedMove(input, lane, order, lane.Intent);
                }
            };
            options.CanRetrySubmitInput = request =>
            {
                if (request is not OrderedMove move) return true;
                lock (lanes) return move.Lane.Intent == move.Intent;
            };
            options.RewriteSubmitInputFrame = (request, frame) => request is OrderedMove move
                ? new OrderedMove((SequencedInput)rewrite(move.Input, frame), move.Lane, move.Order, move.Intent)
                : rewrite(request, frame);
        }

        private static int ResolveFrameSyncRetryLead(int reasonCode, TimeSpan roundTrip, int tickRate, int baseLead)
        {
            var minimum = Math.Max(1, Math.Min(baseLead, MaxFutureLeadFrames));
            if (reasonCode != MobaFrameInputSubmitStatus.FrameAlreadyProcessed) return minimum;

            /*
             * 服务端帧号在第一次请求到达时采样。第一次回程加第二次去程近似一个往返；
             * 保留原有提前帧作为余量，且不超过服务端输入窗口。
             */
            var flightFrames = Math.Ceiling(Math.Max(0d, roundTrip.TotalSeconds) * tickRate);
            return (int)Math.Min(MaxFutureLeadFrames, minimum + flightFrames);
        }
    }
}

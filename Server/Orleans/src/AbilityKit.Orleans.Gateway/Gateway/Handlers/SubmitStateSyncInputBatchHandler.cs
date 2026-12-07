using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Orleans.Gateway.Abstractions;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using MemoryPack;
using Orleans;

namespace AbilityKit.Orleans.Gateway.Handlers;

/// <summary>
/// 状态同步批次入口。身份由已认证连接和当前订阅核对，全部业务命令交原 Host 原子排帧。
/// </summary>
[Core.GatewayHandler(MobaStateSyncInputBatchCodec.OpCode)]
public sealed partial class SubmitStateSyncInputBatchHandler(IClusterClient clusterClient) : GatewayRequestHandlerBase
{
    private static readonly ProtocolPayloadDecoderRegistry Decoders = CreateDecoders();
    private static readonly ProtocolMessageDefinition Definition = BuiltInProtocolCatalogs.All
        .Single(catalog => catalog.CatalogId == MobaProtocolDecoderModule.CatalogId).Messages
        .Single(message => message.Id == "state-input-batch.request");

    private static ProtocolPayloadDecoderRegistry CreateDecoders()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        registry.Register(MobaProtocolDecoderModule.CatalogId, "state-input-batch.request",
            payload => MobaStateSyncInputBatchCodec.Decode(payload.ToArray()));
        return registry;
    }

    public override async ValueTask<GatewayResponse> HandleAsync(GatewayRequest request, GatewaySessionContext context,
        CancellationToken cancellationToken)
    {
        if (context.ConnectionId <= 0 || !context.MobaCatalogs.IsNegotiated || context.ScopedStateSyncInput is not { } source ||
            context.MobaCatalogs.Result?.SelectedSchemaVersions.ContainsKey("state-input-batch.request") != true)
            return GatewayResponse.Error(request.Seq, GatewayStatusCode.Forbidden);
        var decoded = Decoders.Decode(MobaProtocolDecoderModule.CatalogId, Definition, new ArraySegment<byte>(request.Payload), 1);
        if (!decoded.Success || decoded.Value is not MobaStateSyncInputBatchRequest value)
            return GatewayResponse.Error(request.Seq, GatewayStatusCode.BadRequest);
        var account = await RoomGatewayWireMapper.ValidateAccountAsync(clusterClient, value.SessionToken);
        if (string.IsNullOrEmpty(account) || account != context.AccountId ||
            !source.Matches(account, value.BattleId, value.WorldId, value.PlayerId, value.InputGeneration))
            return GatewayResponse.Error(request.Seq, GatewayStatusCode.Forbidden);
        var roomId = await clusterClient.GetGrain<IRoomIdMappingGrain>("global").TryGetAccountRoomAsync(account);
        if (string.IsNullOrEmpty(roomId)) return GatewayResponse.Error(request.Seq, GatewayStatusCode.Forbidden);
        var room = await clusterClient.GetGrain<IRoomGrain>(roomId).GetSnapshotAsync();
        if (room.Summary.RoomId != value.RoomId ||
            !SubmitBattleInputHandler.CanUseScopedInput(room, value.BattleId, value.WorldId, account, value.PlayerId))
            return GatewayResponse.Error(request.Seq, GatewayStatusCode.Forbidden);
        var inputs = value.Commands.Select(command => new BattleInputItem {
            PlayerId = value.PlayerId, OpCode = command.InputOpCode, Payload = command.Payload,
            CommandSequence = (ulong)command.Sequence, InputGeneration = value.InputGeneration,
            SourceConnectionGeneration = context.ConnectionGeneration
        }).ToArray();
        var result = await clusterClient.GetGrain<IBattleLogicHostGrain>(value.BattleId)
            .SubmitInputBatchAsync(value.WorldId, value.RequestedTick, value.ActorId, value.EntityVersion, inputs);
        return GatewayResponse.Ok(request.Seq, MemoryPackSerializer.Serialize(new MobaStateSyncInputBatchResponse {
            Admitted = result.Accepted, RequestedTick = result.RequestedFrame, AdmissionTick = result.AcceptedFrame,
            ServerTick = result.CurrentFrame, Status = result.Status
        }));
    }
}

/// <summary>
/// 登录后的正式目录声明。每条物理连接独立协商，仅开启双方共同支持的新增能力。
/// </summary>
[Core.GatewayHandler(1)]
public sealed partial class AdvertiseProtocolCatalogsHandler : GatewayRequestHandlerBase
{
    private static readonly ProtocolMessageDefinition Definition = BuiltInProtocolCatalogs.All
        .Single(catalog => catalog.CatalogId == "abilitykit.system").Messages
        .Single(message => message.Id == "catalog-advertisement.request");
    private static readonly ProtocolPayloadDecoderRegistry Decoders = CreateDecoders();

    private static ProtocolPayloadDecoderRegistry CreateDecoders()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        registry.Register("abilitykit.system", Definition.Id, payload =>
            ProtocolCatalogAdvertisementCodec.TryDecode(payload.AsSpan(), out var advertisement, out var error)
                ? advertisement : throw new ArgumentException(error));
        return registry;
    }

    public override ValueTask<GatewayResponse> HandleAsync(GatewayRequest request, GatewaySessionContext context,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(context.AccountId))
            return ValueTask.FromResult(GatewayResponse.Error(request.Seq, GatewayStatusCode.Unauthorized));
        try
        {
            var decoded = Decoders.Decode("abilitykit.system", Definition, new ArraySegment<byte>(request.Payload), 1);
            if (!decoded.Success || decoded.Value is not ProtocolCatalogAdvertisement remote)
                return ValueTask.FromResult(GatewayResponse.Error(request.Seq, GatewayStatusCode.BadRequest));
            var registry = BuiltInProtocolCatalogs.CreateRegistry();
            if (!registry.TryNegotiateAdvertisement(remote, out var result) || !result.IsCompatible)
                return ValueTask.FromResult(GatewayResponse.Error(request.Seq, GatewayStatusCode.BadRequest));
            var catalog = remote.Catalogs.SingleOrDefault(item => item.CatalogId == MobaProtocolDecoderModule.CatalogId);
            if (catalog == null || !context.MobaCatalogs.ApplyRemoteCatalog(catalog.ToCatalogDefinition()).IsCompatible)
                return ValueTask.FromResult(GatewayResponse.Error(request.Seq, GatewayStatusCode.BadRequest));
            return ValueTask.FromResult(GatewayResponse.Ok(request.Seq,
                ProtocolCatalogAdvertisementCodec.Encode(ProtocolCatalogAdvertisement.FromCatalogs(BuiltInProtocolCatalogs.All))));
        }
        catch (ArgumentException) { return ValueTask.FromResult(GatewayResponse.Error(request.Seq, GatewayStatusCode.BadRequest)); }
    }
}


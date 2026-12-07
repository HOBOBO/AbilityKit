using AbilityKit.Orleans.Gateway.Handlers;
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using AbilityKit.Protocol.Moba;
using Xunit;

namespace AbilityKit.Orleans.Gateway.Tests;

public sealed class StateSyncBatchBoundaryTests
{
    [Fact]
    public async Task Catalog_advertisement_requires_login_and_is_bound_to_physical_connection()
    {
        var handler = new AdvertiseProtocolCatalogsHandler();
        var context = new GatewaySessionContext(1);
        var request = new GatewayRequest(1, ProtocolCatalogAdvertisementCodec.Encode(
            ProtocolCatalogAdvertisement.FromCatalogs(BuiltInProtocolCatalogs.All)));
        Assert.Equal(GatewayStatusCode.Unauthorized, (await handler.HandleAsync(request, context, default)).StatusCode);
        Assert.False(context.MobaCatalogs.IsNegotiated);
        context.AccountId = "local-account";
        var response = await handler.HandleAsync(request, context, default);
        Assert.Equal(GatewayStatusCode.Success, response.StatusCode);
        Assert.True(ProtocolCatalogAdvertisementCodec.TryDecode(response.Payload, out _, out _));
        Assert.Equal(4, context.MobaCatalogs.Result!.SelectedSchemaVersions["skill-recovery-execution-movement.push"]);
        Assert.False(new GatewaySessionContext(1).MobaCatalogs.IsNegotiated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Batch_requires_both_catalog_and_scoped_subscription_before_host_access(bool negotiate)
    {
        var context = new GatewaySessionContext(1) { AccountId = "local-account" };
        if (negotiate)
            Assert.True(context.MobaCatalogs.ApplyRemoteCatalog(BuiltInProtocolCatalogs.All.Single(
                catalog => catalog.CatalogId == MobaProtocolDecoderModule.CatalogId)).IsCompatible);
        else
            context.ScopedStateSyncInput = new("local-account", "battle", 1, 1, Guid.NewGuid());
        var handler = new SubmitStateSyncInputBatchHandler(null!);
        Assert.Equal(GatewayStatusCode.Forbidden,
            (await handler.HandleAsync(new GatewayRequest(1, []), context, default)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Malformed_or_oversized_advertisement_does_not_negotiate(bool oversized)
    {
        var handler = new AdvertiseProtocolCatalogsHandler();
        var context = new GatewaySessionContext(1) { AccountId = "local-account" };
        var payload = oversized ? new byte[1024 * 1024 + 1] : new byte[] { 1, 2, 3 };
        Assert.Equal(GatewayStatusCode.BadRequest,
            (await handler.HandleAsync(new GatewayRequest(1, payload), context, default)).StatusCode);
        Assert.False(context.MobaCatalogs.IsNegotiated);
    }
}

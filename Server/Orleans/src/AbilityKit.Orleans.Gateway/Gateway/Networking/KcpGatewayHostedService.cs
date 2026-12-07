using System.Net;
using AbilityKit.Network.Host.Kcp;
using AbilityKit.Orleans.Gateway.Abstractions;
using Microsoft.Extensions.Options;

namespace AbilityKit.Orleans.Gateway.Networking;

/// <summary>
/// 可选的战斗 KCP 监听配置，默认不启用。
/// </summary>
public sealed class KcpGatewayOptions : GatewayTransportOptions
{
    public KcpGatewayOptions()
    {
        Enabled = false;
        Host = "127.0.0.1";
        Port = 4000;
    }

    public uint ConversationId { get; set; } = 1;
    public int MaxSessions { get; set; } = 128;
    public int IdleTimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// 装配可选的 KCP 监听器；网关会话、成帧和请求分发由通用适配器处理。
/// </summary>
public sealed class KcpGatewayHostedService(
    IOptions<KcpGatewayOptions> options,
    IGatewayTransportEvents events,
    ILogger<KcpGatewayHostedService> logger) : BackgroundService
{
    private const int SendChunkSize = 16 * 1024;
    private readonly GatewayChannelListenerAdapter _adapter = new(events, logger);

    public string? BoundEndpoint => _adapter.BoundEndpoint;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = options.Value;
        if (!config.Enabled) return Task.CompletedTask;
        if (!IPAddress.TryParse(config.Host, out var address) || config.Port is < 0 or > 65535 ||
            config.ConversationId == 0 || config.MaxSessions <= 0 || config.IdleTimeoutSeconds <= 0)
            throw new InvalidOperationException("KCP 网关监听配置无效。");

        var listener = new KcpChannelListener(new KcpChannelListenerOptions
        {
            Address = address, Port = config.Port, ConversationId = config.ConversationId
        });
        return _adapter.RunAsync(listener, "KCP", config.MaxSessions,
            TimeSpan.FromSeconds(config.IdleTimeoutSeconds), SendChunkSize, stoppingToken);
    }
}

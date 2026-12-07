using AbilityKit.Network.Protocol;
using AbilityKit.Network.Transport.Kcp;
using AbilityKit.Orleans.Gateway.Abstractions;
using AbilityKit.Orleans.Gateway.Networking;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AbilityKit.Orleans.Gateway.Tests;

public sealed class KcpGatewayLifecycleTests
{
    [Fact]
    public async Task KcpGateway_ReassemblesLargeMessagesAndReleasesSession()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var events = new TransportEvents();
        using var server = new KcpGatewayHostedService(Options.Create(new KcpGatewayOptions { Enabled = true, Port = 0 }),
            events, NullLogger<KcpGatewayHostedService>.Instance);
        await server.StartAsync(deadline.Token);
        var client = new KcpTransport(new KcpTransportOptions { SendChunkSize = 16 * 1024 });
        try
        {
            while (server.BoundEndpoint == null) await Task.Delay(10, deadline.Token);
            var endpoint = System.Net.IPEndPoint.Parse(server.BoundEndpoint);
            var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reader = new NetworkFrameReader();
            client.BytesReceived += bytes =>
            {
                reader.Append(bytes);
                if (reader.TryRead(out var header, out var payload) && header.OpCode == 100 && header.Seq == 7)
                    reply.TrySetResult(payload.ToArray());
            };
            client.Connect(endpoint.Address.ToString(), endpoint.Port);
            var expected = new byte[320 * 1024];
            new Random(17).NextBytes(expected);
            var frame = new byte[NetworkFrameCodec.GetFrameSize(expected.Length)];
            NetworkFrameCodec.WriteFrame(frame, new NetworkPacketHeader(NetworkPacketFlags.Request, 100, 7, (uint)expected.Length), expected);
            client.Send(new ArraySegment<byte>(frame));

            var request = await events.Request.Task.WaitAsync(deadline.Token);
            Assert.Equal("KCP", request.Session.TransportName);
            Assert.Equal(expected, request.Payload);
            await request.Session.SendResponseAsync(request.OpCode, request.Sequence, request.Payload, deadline.Token);
            Assert.Equal(expected, await reply.Task.WaitAsync(deadline.Token));

            await server.StopAsync(deadline.Token);
            Assert.Equal(request.Session.ConnectionId, await events.Closed.Task.WaitAsync(deadline.Token));
            Assert.Null(server.BoundEndpoint);
        }
        finally
        {
            client.Close();
            await server.StopAsync(CancellationToken.None);
        }
    }

    private sealed class TransportEvents : IGatewayTransportEvents
    {
        private IGatewayTransportSession? _session;
        internal TaskCompletionSource<(IGatewayTransportSession Session, uint OpCode, uint Sequence, byte[] Payload)> Request { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<long> Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnConnected(IGatewayTransportSession session) => _session = session;
        public void OnRequest(long connectionId, uint opCode, uint seq, byte[] payload)
        {
            if (_session?.ConnectionId == connectionId) Request.TrySetResult((_session, opCode, seq, payload));
        }
        public void OnClosed(long connectionId) => Closed.TrySetResult(connectionId);
    }
}

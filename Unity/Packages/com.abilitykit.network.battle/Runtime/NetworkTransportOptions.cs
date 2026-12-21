using System;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Observability;
using AbilityKit.Network.Runtime.Sync;
using AbilityKit.Network.Sdk;

namespace AbilityKit.Network.Battle
{
    /// <summary>Controls whether a prebuilt SDK client is borrowed or disposed with the battle transport.</summary>
    public enum NetworkSdkClientOwnership
    {
        Borrowed = 0,
        Owned = 1
    }

    public sealed class NetworkTransportOptions
    {
        public string Host = "127.0.0.1";
        public int Port = 0;

        public uint OpRenewSession;
        public string SessionToken;
        public Func<string, ArraySegment<byte>> SerializeRenewSession;
        /// <summary>
        /// 每条物理连接续期后、订阅前的可选协议协商操作码；零表示无需协商。
        /// </summary>
        public uint OpNegotiateProtocol;
        /// <summary>
        /// 为本次连接构建协议声明。
        /// </summary>
        public Func<ArraySegment<byte>> SerializeProtocolAdvertisement;
        /// <summary>
        /// 校验本次连接的能力交集；抛出异常时不订阅，也不开放输入。
        /// </summary>
        public Action<ArraySegment<byte>> ValidateProtocolAdvertisement;
        public uint OpPostAuthentication;
        /// <summary>
        /// 此传输选用的状态同步输入代际；空值表示使用原输入与订阅入口。
        /// </summary>
        public Guid StateSyncInputGeneration
        {
            get { lock (_inputGate) return _inputGeneration; }
            set
            {
                lock (_inputGate)
                {
                    if (_inputGeneration == value) return;
                    if (_producerConnected) throw new InvalidOperationException("连接建立后不能直接替换输入代际。");
                    _inputGeneration = value;
                    _inputSequence = 0;
                }
            }
        }

        private readonly object _inputGate = new object();
        private Guid _inputGeneration;
        private ulong _inputSequence;
        private bool _producerConnected;

        /// <summary>
        /// 首次连接沿用装配代际；后续物理连接必须在订阅和输入开放前更换生产者。
        /// </summary>
        internal void BeginStateSyncConnection()
        {
            lock (_inputGate)
            {
                if (_inputGeneration == Guid.Empty) return;
                if (_producerConnected)
                {
                    _inputGeneration = Guid.NewGuid();
                    _inputSequence = 0;
                }
                _producerConnected = true;
            }
        }

        /// <summary>
        /// 仅为当前状态同步生产者分配序号。已退役的输入不能占用新代首号。
        /// </summary>
        public ulong NextStateSyncInputSequence(Guid expectedGeneration)
        {
            lock (_inputGate)
            {
                if (expectedGeneration == Guid.Empty || expectedGeneration != _inputGeneration)
                    throw new InvalidOperationException("状态同步输入生产者已失效。");
                return checked(++_inputSequence);
            }
        }

        public Func<ArraySegment<byte>> SerializePostAuthentication;
        public Func<string, long, ArraySegment<byte>> SerializePostAuthenticationWithReliableEventCursor;
        /// <summary>
        /// 在连接鉴权完成前校验订阅应答；抛出异常时不开放此连接的输入。
        /// </summary>
        public Action<ArraySegment<byte>> ValidatePostAuthenticationResponse;
        public Func<string> GetReliableEventEpoch;
        public Func<long> GetReliableEventLastAcknowledgedSequence;

        public Func<ITransport> TransportFactory;

        /// <summary>Optional response envelope used by the connected gateway transport.</summary>
        public IRequestResponseEnvelopeCodec ResponseEnvelopeCodec;

        /// <summary>
        /// Optional: inject an existing <c>IConnection</c> (e.g. shared room+battle single-socket topology).
        /// If set, <see cref="TransportFactory"/> is ignored and <see cref="Host"/>/<see cref="Port"/> need not be set.
        /// </summary>
        public Func<IConnection> ConnectionFactory;

        /// <summary>
        /// Optional prebuilt SDK client. When set, connection and transport factories are ignored.
        /// The default ownership is <see cref="NetworkSdkClientOwnership.Borrowed"/>.
        /// </summary>
        public NetworkSdkClient SdkClient;

        /// <summary>
        /// Optional SDK client factory. Its returned client is owned by the battle transport.
        /// It cannot be combined with <see cref="SdkClient"/>.
        /// </summary>
        public Func<NetworkSdkClient> SdkClientFactory;

        /// <summary>Ownership applied only to <see cref="SdkClient"/>.</summary>
        public NetworkSdkClientOwnership SdkClientOwnership;

        public IFrameCodec FrameCodec;

        /// <summary>
        /// Configures the complete connection runtime when the battle transport builds its own SDK client.
        /// Set to null to use SDK defaults. The initial value preserves the historical Battle reconnect preset.
        /// </summary>
        public Action<ConnectionOptions> ConfigureConnection = ApplyBattleConnectionDefaults;

        /// <summary>
        /// Optional packet observer installed only when this transport builds its SDK client from
        /// <see cref="TransportFactory"/>. Prebuilt SDK clients and injected connections must
        /// configure observation at their own composition boundary.
        /// </summary>
        public INetworkTrafficObserver TrafficObserver;

        /// <summary>Configures metadata and payload-preview policy for <see cref="TrafficObserver"/>.</summary>
        public Action<NetworkTrafficCaptureOptions> ConfigureTrafficCapture;

        public uint OpCreateWorld;
        public uint OpJoin;
        public uint OpLeave;
        public uint OpSubmitInput;
        public int SubmitInputRetryFrameLead = 2;

        /// <summary>
        /// 可选：根据首次尝试的应答和往返耗时，计算相对服务端帧的重试提前量。
        /// 未配置时使用固定的 SubmitInputRetryFrameLead。
        /// </summary>
        public Func<NetworkSubmitInputResponse, TimeSpan, int> ResolveSubmitInputRetryFrameLead;

        public uint OpFramePushed;
        public uint OpSnapshotPushed;
        public uint OpDeltaSnapshotPushed;
        public uint OpReliableEventsPushed;
        public uint OpAcknowledgeReliableEvents;
        public uint OpRequestFullStateSync;

        public Func<object, ArraySegment<byte>> SerializeCreateWorld;
        public Func<object, ArraySegment<byte>> SerializeJoin;
        public Func<object, ArraySegment<byte>> SerializeLeave;
        public Func<object, object> PrepareSubmitInput;
        public Func<object, ArraySegment<byte>> SerializeSubmitInput;
        public Func<object, int, object> RewriteSubmitInputFrame;
        /// <summary>
        /// 在改帧重投前检查原请求是否仍有效；未配置时保持既有重投策略。
        /// </summary>
        public Func<object, bool> CanRetrySubmitInput;
        public Func<ArraySegment<byte>, NetworkSubmitInputResponse> DeserializeSubmitInputResponse;
        /// <summary>
        /// 可选：观测每次收到应答的提交尝试（含重投）。时间戳使用本地 Stopwatch 时钟。
        /// </summary>
        public Action<object, NetworkSubmitInputAttempt> ObserveSubmitInputAttempt;

        public Func<ArraySegment<byte>, AbilityKit.Ability.Host.FramePacket> DeserializeFramePushed;
        public Func<ArraySegment<byte>, object> DeserializeSnapshotPushed;
        public Func<ArraySegment<byte>, object> DeserializeReliableEventsPushed;
        public Func<string, long, ArraySegment<byte>> SerializeAcknowledgeReliableEvents;
        public Func<ArraySegment<byte>, long> DeserializeAcknowledgeReliableEventsResponse;
        public Func<string, int, ArraySegment<byte>> SerializeRequestFullStateSync;
        public Func<ArraySegment<byte>, bool> DeserializeRequestFullStateSyncResponse;
        public Action<int> OnSubmitInputAck;

        public bool HasSdkClientSource => SdkClient != null || SdkClientFactory != null;

        /// <summary>Applies the legacy Battle reconnect cadence without coupling it to NetworkTransport.</summary>
        public static void ApplyBattleConnectionDefaults(ConnectionOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            options.EnableReconnect = true;
            options.ReconnectInitialDelay = TimeSpan.FromSeconds(ReconnectBackoffPolicy.BaseDelaySeconds);
            options.ReconnectMaxDelay = TimeSpan.FromSeconds(ReconnectBackoffPolicy.MaxDelaySeconds);
            options.ReconnectBackoffMultiplier = 2d;
            options.ReconnectMaxAttempts = ReconnectBackoffPolicy.MaxAttempts;
        }
    }

    /// <summary>
    /// 单次输入请求与应答的采样，不代表整个提交或最终结算。
    /// </summary>
    public readonly struct NetworkSubmitInputAttempt
    {
        public readonly int Index;
        public readonly long SentTimestamp;
        public readonly long ReceivedTimestamp;
        /// <summary>
        /// 默认请求客户端完成响应前的单调时间戳；零表示没有该采样。
        /// </summary>
        public readonly long ResponseReadyTimestamp;
        public readonly NetworkSubmitInputResponse Response;

        public NetworkSubmitInputAttempt(int index, long sentTimestamp, long receivedTimestamp,
            NetworkSubmitInputResponse response)
            : this(index, sentTimestamp, receivedTimestamp, response, 0)
        {
        }

        /// <summary>
        /// 记录一次应答在请求客户端和调用方断点上的时间。
        /// </summary>
        public NetworkSubmitInputAttempt(int index, long sentTimestamp, long receivedTimestamp,
            NetworkSubmitInputResponse response, long responseReadyTimestamp)
        {
            Index = index;
            SentTimestamp = sentTimestamp;
            ReceivedTimestamp = receivedTimestamp;
            ResponseReadyTimestamp = responseReadyTimestamp;
            Response = response;
        }
    }

    public readonly struct NetworkSubmitInputResponse
    {
        public readonly bool Accepted;
        public readonly int ServerFrame;
        public readonly int ReasonCode;
        public readonly bool RetryAtAuthoritativeFrame;
        public readonly string Status;
        public readonly string Message;
        /// <summary>The frame the server accepted the input at (statesync lag-compensation health).</summary>
        public readonly int AcceptedFrame;
        /// <summary>Server-side timestamp (UTC ticks) at accept, for lag-compensation validation.</summary>
        public readonly long ServerTicks;
        /// <summary>Server signaled that the client should request a full-state resync.</summary>
        public readonly bool ShouldResync;

        public NetworkSubmitInputResponse(
            bool accepted,
            int serverFrame,
            int reasonCode,
            bool retryAtAuthoritativeFrame,
            string status = null,
            string message = null,
            int acceptedFrame = 0,
            long serverTicks = 0,
            bool shouldResync = false)
        {
            Accepted = accepted;
            ServerFrame = serverFrame;
            ReasonCode = reasonCode;
            RetryAtAuthoritativeFrame = retryAtAuthoritativeFrame;
            Status = status ?? string.Empty;
            Message = message ?? string.Empty;
            AcceptedFrame = acceptedFrame;
            ServerTicks = serverTicks;
            ShouldResync = shouldResync;
        }
    }
}

#nullable enable

using System;
using System.Collections.Generic;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime.Observability;
using AbilityKit.Protocol;
using AbilityKit.Protocol.Catalog;

namespace AbilityKit.Network.Sdk.Observability
{
    /// <summary>Resolved view of one captured packet for editor, diagnostics, or export layers.</summary>
    public sealed class NetworkTrafficInspectionRow
    {
        private readonly ProtocolDecodeResult _decode;
        private readonly Lazy<ProtocolDecodeResult>? _deferredDecode;

        internal NetworkTrafficInspectionRow(
            NetworkTrafficEvent traffic,
            IReadOnlyList<ProtocolMessageDefinition> candidates,
            string? resolvedCatalogId,
            ProtocolDecodeResult decode)
        {
            Traffic = traffic ?? throw new ArgumentNullException(nameof(traffic));
            Candidates = candidates ?? throw new ArgumentNullException(nameof(candidates));
            ResolvedCatalogId = resolvedCatalogId;
            _decode = decode;
        }

        internal NetworkTrafficInspectionRow(NetworkTrafficEvent traffic,
            IReadOnlyList<ProtocolMessageDefinition> candidates, string? resolvedCatalogId,
            Func<ProtocolDecodeResult> decode)
        {
            Traffic = traffic;
            Candidates = candidates;
            ResolvedCatalogId = resolvedCatalogId;
            _deferredDecode = new Lazy<ProtocolDecodeResult>(decode);
        }

        /// <summary>Original immutable transport observation.</summary>
        public NetworkTrafficEvent Traffic { get; }

        /// <summary>Catalog definitions matching the available transport identity.</summary>
        public IReadOnlyList<ProtocolMessageDefinition> Candidates { get; }

        /// <summary>The resolved message, or null when the packet is unknown or ambiguous.</summary>
        public ProtocolMessageDefinition? Message => Candidates.Count == 1 ? Candidates[0] : null;

        /// <summary>True when exactly one catalog message matches the packet.</summary>
        public bool IsKnown => Message != null;

        /// <summary>True when more than one catalog message matches the packet.</summary>
        public bool IsAmbiguous => Candidates.Count > 1;

        /// <summary>
        /// 唯一匹配的消息所属目录，可以不同于连接主目录；未匹配或多义时为 null。
        /// </summary>
        public string? ResolvedCatalogId { get; }

        /// <summary>
        /// 是否为带传输心跳标记的控制包。心跳不依赖业务目录或正文解码器。
        /// </summary>
        public bool IsHeartbeat => NetworkTrafficInspector.IsHeartbeat(Traffic.Flags);

        /// <summary>Decoded payload value or a contained diagnostic explaining why decoding failed.</summary>
        public ProtocolDecodeResult Decode => _deferredDecode?.Value ?? _decode;
    }

    /// <summary>
    /// Joins transport observations with project-owned protocol metadata and decoders. This is
    /// intentionally a plain runtime service so Unity editor windows, headless tools, and local
    /// diagnostics can share the exact same matching and truncation behavior.
    /// </summary>
    public sealed class NetworkTrafficInspector
    {
        private readonly ProtocolCatalogRegistry _catalogs;
        private readonly ProtocolPayloadDecoderRegistry _decoders;

        /// <summary>Creates an inspector over the supplied catalog and decoder registries.</summary>
        public NetworkTrafficInspector(
            ProtocolCatalogRegistry catalogs,
            ProtocolPayloadDecoderRegistry decoders)
        {
            _catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
            _decoders = decoders ?? throw new ArgumentNullException(nameof(decoders));
        }

        /// <summary>Creates a stable inspection snapshot from a bounded traffic collector.</summary>
        public IReadOnlyList<NetworkTrafficInspectionRow> Inspect(NetworkTrafficRingBuffer buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            return Inspect(buffer.Snapshot());
        }

        /// <summary>Inspects an existing stable sequence of captured traffic events.</summary>
        public IReadOnlyList<NetworkTrafficInspectionRow> Inspect(
            IReadOnlyList<NetworkTrafficEvent> traffic) => Inspect(traffic, false);

        /// <summary>
        /// 先解析列表所需的协议目录，仅在读取某行 Decode 时解码并缓存结果。
        /// </summary>
        public IReadOnlyList<NetworkTrafficInspectionRow> InspectDeferred(
            IReadOnlyList<NetworkTrafficEvent> traffic) => Inspect(traffic, true);

        private IReadOnlyList<NetworkTrafficInspectionRow> Inspect(
            IReadOnlyList<NetworkTrafficEvent> traffic, bool deferDecode)
        {
            if (traffic == null) throw new ArgumentNullException(nameof(traffic));

            var rows = new NetworkTrafficInspectionRow[traffic.Count];
            for (var i = 0; i < traffic.Count; i++)
            {
                var item = traffic[i] ?? throw new ArgumentException(
                    "Traffic collections cannot contain null events.", nameof(traffic));
                rows[i] = InspectOne(item, deferDecode);
            }

            return rows;
        }

        private NetworkTrafficInspectionRow InspectOne(NetworkTrafficEvent traffic, bool deferDecode)
        {
            var candidates = FindMessages(_catalogs, traffic.Connection, traffic.Direction,
                traffic.OpCode, traffic.Flags, out var resolvedCatalogId);

            return deferDecode
                ? new NetworkTrafficInspectionRow(traffic, candidates, resolvedCatalogId,
                    () => Decode(traffic, candidates, resolvedCatalogId))
                : new NetworkTrafficInspectionRow(traffic, candidates, resolvedCatalogId,
                    Decode(traffic, candidates, resolvedCatalogId));
        }

        private ProtocolDecodeResult Decode(NetworkTrafficEvent traffic,
            IReadOnlyList<ProtocolMessageDefinition> candidates, string? resolvedCatalogId)
        {
            ProtocolDecodeResult decode;
            if (IsHeartbeat(traffic.Flags))
                decode = ProtocolDecodeResult.Decoded(null);
            else if (candidates.Count == 0)
                decode = ProtocolDecodeResult.Failed(
                    "No protocol message matches the header in the connection's configured catalogs.",
                    ProtocolDecodeFailureKind.UnknownMessage);
            else if (candidates.Count > 1)
                decode = ProtocolDecodeResult.Failed(
                    "Protocol identity is ambiguous: more than one definition matches this traffic event.",
                    ProtocolDecodeFailureKind.AmbiguousMessage);
            else if (traffic.IsPayloadPreviewTruncated)
                decode = ProtocolDecodeResult.Failed(
                    "Payload preview is truncated; capture the complete payload before decoding.",
                    ProtocolDecodeFailureKind.PayloadPreviewTruncated);
            else
            {
                var payload = new ArraySegment<byte>(traffic.PayloadPreview.ToArray());
                decode = _decoders.Decode(resolvedCatalogId!, candidates[0], payload);
            }

            return decode;
        }

        private const NetworkPacketFlags KindFlags = NetworkPacketFlags.Request |
            NetworkPacketFlags.Response | NetworkPacketFlags.ServerPush;

        internal static bool IsHeartbeat(NetworkPacketFlags flags) =>
            (flags & (NetworkPacketFlags.Heartbeat | KindFlags)) == NetworkPacketFlags.Heartbeat;

        internal static IReadOnlyList<ProtocolMessageDefinition> FindMessages(
            ProtocolCatalogRegistry catalogs, NetworkTrafficConnectionContext connection,
            NetworkTrafficDirection direction, uint opCode, NetworkPacketFlags flags,
            out string? resolvedCatalogId)
        {
            resolvedCatalogId = null;
            if ((flags & NetworkPacketFlags.Heartbeat) != 0) return Array.Empty<ProtocolMessageDefinition>();

            var protocolDirection = direction == NetworkTrafficDirection.Outbound
                ? ProtocolDirection.ClientToServer : ProtocolDirection.ServerToClient;
            var kindFlags = flags & KindFlags;
            ProtocolPacketKind? kind = null;
            switch (kindFlags)
            {
                case NetworkPacketFlags.None: break;
                case NetworkPacketFlags.Request: kind = ProtocolPacketKind.Request; break;
                case NetworkPacketFlags.Response: kind = ProtocolPacketKind.Response; break;
                case NetworkPacketFlags.ServerPush: kind = ProtocolPacketKind.Push; break;
                default: return Array.Empty<ProtocolMessageDefinition>();
            }

            var matches = catalogs.FindMessages(connection.CatalogId, opCode, protocolDirection, kind);
            var catalogId = connection.CatalogId;
            List<ProtocolMessageDefinition>? combined = null;
            foreach (var additionalCatalogId in connection.AdditionalCatalogIds)
            {
                var additional = catalogs.FindMessages(additionalCatalogId, opCode, protocolDirection, kind);
                if (additional.Count == 0) continue;
                if (matches.Count == 0)
                {
                    matches = additional;
                    catalogId = additionalCatalogId;
                }
                else
                {
                    combined ??= new List<ProtocolMessageDefinition>(matches);
                    combined.AddRange(additional);
                }
            }
            if (combined != null) return combined.AsReadOnly();
            if (matches.Count == 1) resolvedCatalogId = catalogId;
            return matches;
        }
    }
}

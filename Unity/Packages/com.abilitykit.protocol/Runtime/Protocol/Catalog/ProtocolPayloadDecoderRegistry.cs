#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Protocol.Catalog
{
    public delegate object? ProtocolPayloadDecoder(ArraySegment<byte> payload);

    public enum ProtocolDecodeFailureKind
    {
        None = 0,
        InvalidRequest = 1,
        DecoderNotRegistered = 2,
        UnsupportedSchemaVersion = 3,
        PayloadTooLarge = 4,
        DecoderException = 5,
        UnknownMessage = 6,
        AmbiguousMessage = 7,
        PayloadPreviewTruncated = 8,
        MalformedPayload = 9
    }

    public readonly struct ProtocolDecodeResult
    {
        private ProtocolDecodeResult(
            bool success,
            object? value,
            string error,
            ProtocolDecodeFailureKind failureKind)
        {
            Success = success;
            Value = value;
            Error = error ?? string.Empty;
            FailureKind = failureKind;
        }

        public bool Success { get; }
        public object? Value { get; }
        public string Error { get; }
        public ProtocolDecodeFailureKind FailureKind { get; }

        public static ProtocolDecodeResult Decoded(object? value) =>
            new ProtocolDecodeResult(true, value, string.Empty, ProtocolDecodeFailureKind.None);

        public static ProtocolDecodeResult Failed(
            string error,
            ProtocolDecodeFailureKind failureKind = ProtocolDecodeFailureKind.InvalidRequest) =>
            new ProtocolDecodeResult(false, null, error, failureKind);
    }

    /// <summary>
    /// 按独立的目录标识和消息标识保存解码委托；注册锁不覆盖委托执行。
    /// </summary>
    public sealed class ProtocolPayloadDecoderRegistry
    {
        private readonly object _gate = new object();
        private readonly Dictionary<(string CatalogId, string MessageId), ProtocolPayloadDecoder> _decoders =
            new Dictionary<(string CatalogId, string MessageId), ProtocolPayloadDecoder>();

        /// <summary>
        /// 注册解码器；同一目录标识和消息标识已注册时抛出异常，不覆盖已有委托。
        /// </summary>
        public void Register(string catalogId, string messageId, ProtocolPayloadDecoder decoder)
        {
            if (!TryRegister(catalogId, messageId, decoder))
                throw new InvalidOperationException($"A payload decoder for '{catalogId}/{messageId}' is already registered.");
        }

        /// <summary>
        /// 校验参数并尝试注册；同一身份已存在时返回假，保留首次注册的委托。
        /// </summary>
        public bool TryRegister(string catalogId, string messageId, ProtocolPayloadDecoder decoder)
        {
            if (string.IsNullOrWhiteSpace(catalogId))
                throw new ArgumentException("Catalog id is required.", nameof(catalogId));
            if (string.IsNullOrWhiteSpace(messageId))
                throw new ArgumentException("Message id is required.", nameof(messageId));
            if (decoder == null) throw new ArgumentNullException(nameof(decoder));

            lock (_gate)
                return _decoders.TryAdd((catalogId, messageId), decoder);
        }

        /// <summary>
        /// 查询该身份是否已有解码器，不执行委托。
        /// </summary>
        public bool IsRegistered(string catalogId, string messageId)
        {
            if (string.IsNullOrWhiteSpace(catalogId)) return false;
            if (string.IsNullOrWhiteSpace(messageId)) return false;

            lock (_gate)
            {
                return _decoders.ContainsKey((catalogId, messageId));
            }
        }

        /// <summary>
        /// 按身份解码，不检查目录的版本范围和载荷上限，仅用于可信的本地调用。
        /// </summary>
        public ProtocolDecodeResult Decode(
            string catalogId,
            string messageId,
            ArraySegment<byte> payload)
        {
            return DecodeRegistered(catalogId, messageId, payload);
        }

        /// <summary>
        /// 先检查消息版本和载荷上限，再调用已注册的解码器。
        /// 未提供线上版本时只跳过版本检查，仍检查大小；载荷结构由解码委托验证。
        /// </summary>
        public ProtocolDecodeResult Decode(
            string catalogId,
            ProtocolMessageDefinition definition,
            ArraySegment<byte> payload,
            int? schemaVersion = null)
        {
            if (string.IsNullOrWhiteSpace(catalogId))
                return ProtocolDecodeResult.Failed(
                    "Catalog id is required.",
                    ProtocolDecodeFailureKind.InvalidRequest);
            if (definition == null)
                return ProtocolDecodeResult.Failed(
                    "Protocol message definition is required.",
                    ProtocolDecodeFailureKind.InvalidRequest);
            if (payload.Count < 0)
                return ProtocolDecodeResult.Failed(
                    "Payload segment is invalid.",
                    ProtocolDecodeFailureKind.InvalidRequest);
            if (schemaVersion.HasValue &&
                (schemaVersion.Value < definition.MinimumSchemaVersion ||
                 schemaVersion.Value > definition.MaximumSchemaVersion))
            {
                return ProtocolDecodeResult.Failed(
                    $"Schema version {schemaVersion.Value} is outside the supported range " +
                    $"{definition.MinimumSchemaVersion}..{definition.MaximumSchemaVersion}.",
                    ProtocolDecodeFailureKind.UnsupportedSchemaVersion);
            }
            if (payload.Count > definition.MaximumPayloadBytes)
            {
                return ProtocolDecodeResult.Failed(
                    $"Payload length {payload.Count} exceeds the maximum " +
                    $"{definition.MaximumPayloadBytes} bytes.",
                    ProtocolDecodeFailureKind.PayloadTooLarge);
            }

            return DecodeRegistered(catalogId, definition.Id, payload);
        }

        private ProtocolDecodeResult DecodeRegistered(
            string catalogId,
            string messageId,
            ArraySegment<byte> payload)
        {
            ProtocolPayloadDecoder? decoder;
            lock (_gate)
            {
                if (!_decoders.TryGetValue((catalogId, messageId), out decoder))
                    return ProtocolDecodeResult.Failed(
                        "No payload decoder is registered.",
                        ProtocolDecodeFailureKind.DecoderNotRegistered);
            }

            try
            {
                return ProtocolDecodeResult.Decoded(decoder(payload));
            }
            catch (Exception exception)
            {
                return ProtocolDecodeResult.Failed(
                    exception.Message,
                    ProtocolDecodeFailureKind.DecoderException);
            }
        }
    }
}

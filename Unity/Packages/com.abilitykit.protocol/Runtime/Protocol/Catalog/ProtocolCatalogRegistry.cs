#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Protocol.Catalog
{
    /// <summary>
    /// 保存已验证的协议目录，分别按逻辑身份和传输身份查询消息定义。
    /// </summary>
    public sealed class ProtocolCatalogRegistry
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, ProtocolCatalogDefinition> _catalogs =
            new Dictionary<string, ProtocolCatalogDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<ProtocolMessageKey, ProtocolMessageDefinition> _messagesByKey =
            new Dictionary<ProtocolMessageKey, ProtocolMessageDefinition>();
        private readonly Dictionary<(string CatalogId, string MessageId), ProtocolMessageDefinition> _messagesById =
            new Dictionary<(string CatalogId, string MessageId), ProtocolMessageDefinition>();

        /// <summary>
        /// 验证并注册一个目录；不替换已注册的同名目录。
        /// </summary>
        public void Register(ProtocolCatalogDefinition catalog)
        {
            var validation = ProtocolCatalogValidator.Validate(catalog);
            if (!validation.IsValid)
                throw new ArgumentException(validation.Diagnostics[0].ToString(), nameof(catalog));

            lock (_gate)
            {
                if (_catalogs.ContainsKey(catalog.CatalogId))
                    throw new InvalidOperationException($"Protocol catalog '{catalog.CatalogId}' is already registered.");

                for (var i = 0; i < catalog.Messages.Count; i++)
                {
                    var message = catalog.Messages[i];
                    var key = message.CreateKey(catalog.CatalogId);
                    if (_messagesById.ContainsKey((catalog.CatalogId, message.Id)) || _messagesByKey.ContainsKey(key))
                        throw new InvalidOperationException($"Protocol message '{catalog.CatalogId}/{message.Id}' conflicts with an existing registration.");
                }

                _catalogs.Add(catalog.CatalogId, catalog);
                for (var i = 0; i < catalog.Messages.Count; i++)
                {
                    var message = catalog.Messages[i];
                    _messagesById.Add((catalog.CatalogId, message.Id), message);
                    _messagesByKey.Add(message.CreateKey(catalog.CatalogId), message);
                }
            }
        }

        /// <summary>
        /// 按区分大小写的目录标识查询已注册的目录。
        /// </summary>
        public bool TryGetCatalog(string catalogId, out ProtocolCatalogDefinition? catalog)
        {
            lock (_gate)
                return _catalogs.TryGetValue(catalogId ?? string.Empty, out catalog);
        }

        /// <summary>
        /// 返回当前目录集合的浅拷贝，不承诺枚举顺序。
        /// </summary>
        public IReadOnlyList<ProtocolCatalogDefinition> Snapshot()
        {
            lock (_gate)
            {
                var catalogs = new ProtocolCatalogDefinition[_catalogs.Count];
                _catalogs.Values.CopyTo(catalogs, 0);
                return catalogs;
            }
        }

        /// <summary>
        /// 分别按序号规则比较目录标识和消息标识；不拼接或解析分隔符。
        /// </summary>
        public bool TryGetMessage(
            string catalogId,
            string messageId,
            out ProtocolMessageDefinition? message)
        {
            lock (_gate)
                return _messagesById.TryGetValue((catalogId, messageId), out message);
        }

        /// <summary>
        /// 在接收解码前选取本地消息与对端范围共同支持的最高版本。
        /// </summary>
        public bool TryNegotiateSchemaVersion(
            string catalogId,
            string messageId,
            int peerMinimumSchemaVersion,
            int peerMaximumSchemaVersion,
            out int selectedSchemaVersion)
        {
            if (!TryGetMessage(catalogId, messageId, out var message) || message == null)
            {
                selectedSchemaVersion = 0;
                return false;
            }

            return ProtocolSchemaVersionNegotiator.TrySelect(
                message,
                peerMinimumSchemaVersion,
                peerMaximumSchemaVersion,
                out selectedSchemaVersion);
        }

        /// <summary>
        /// 用已注册的同名目录与对端定义协商，返回兼容性结果，不变更本地注册。
        /// </summary>
        public bool TryNegotiateCatalog(
            ProtocolCatalogDefinition remote,
            out ProtocolCatalogNegotiationResult? result)
        {
            if (remote == null)
            {
                result = null;
                return false;
            }

            lock (_gate)
            {
                if (!_catalogs.TryGetValue(remote.CatalogId, out var local))
                {
                    result = null;
                    return false;
                }

                result = ProtocolCatalogNegotiator.Negotiate(local, remote);
                return result.IsCompatible;
            }
        }

        /// <summary>
        /// 为一条连接协商多目录通告；忽略非共有目录，共有目录必须通过身份和版本范围检查。
        /// </summary>
        public bool TryNegotiateAdvertisement(
            ProtocolCatalogAdvertisement remoteAdvertisement,
            out ProtocolCatalogAdvertisementNegotiationResult? result)
        {
            if (remoteAdvertisement == null)
            {
                result = null;
                return false;
            }

            lock (_gate)
            {
                var localCatalogs = new ProtocolCatalogDefinition[_catalogs.Count];
                _catalogs.Values.CopyTo(localCatalogs, 0);
                result = ProtocolCatalogAdvertisementNegotiator.Negotiate(
                    localCatalogs,
                    remoteAdvertisement);
                return result.IsCompatible;
            }
        }

        /// <summary>
        /// 按完整传输键精确查询消息定义，不根据操作码猜测方向或包类型。
        /// </summary>
        public bool TryGetMessage(
            in ProtocolMessageKey key,
            out ProtocolMessageDefinition? message)
        {
            lock (_gate)
                return _messagesByKey.TryGetValue(key, out message);
        }

        /// <summary>
        /// 按目录、操作码和方向查找定义；未指定包类型且有多项匹配时，调用方须判定歧义。
        /// </summary>
        public IReadOnlyList<ProtocolMessageDefinition> FindMessages(
            string catalogId,
            uint opCode,
            ProtocolDirection direction,
            ProtocolPacketKind? kind = null)
        {
            var matches = new List<ProtocolMessageDefinition>();
            lock (_gate)
            {
                foreach (var catalog in _catalogs.Values)
                {
                    if (!string.Equals(catalog.CatalogId, catalogId, StringComparison.Ordinal))
                        continue;

                    foreach (var message in catalog.Messages)
                    {
                        if (message.OpCode != opCode ||
                            (message.Direction != direction &&
                             message.Direction != ProtocolDirection.Bidirectional) ||
                            (kind.HasValue && message.Kind != kind.Value))
                            continue;

                        matches.Add(message);
                    }
                }
            }

            return matches.ToArray();
        }
    }
}

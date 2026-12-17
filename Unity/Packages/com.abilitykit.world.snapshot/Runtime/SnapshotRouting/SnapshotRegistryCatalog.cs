using System;
using System.Collections.Generic;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 按加入顺序保存快照注册项，并以区分大小写的标识进行查找。
    /// </summary>
    public sealed class SnapshotRegistryCatalog
    {
        private readonly List<IIdentifiedSnapshotRegistry> _registries = new List<IIdentifiedSnapshotRegistry>();
        private readonly Dictionary<string, IIdentifiedSnapshotRegistry> _byId = new Dictionary<string, IIdentifiedSnapshotRegistry>(StringComparer.Ordinal);

        /// <summary>
        /// 获取按加入顺序排列的只读接口视图，后续加入的项在同一视图可见。
        /// </summary>
        public IReadOnlyList<IIdentifiedSnapshotRegistry> Registries => _registries;

        /// <summary>
        /// 将注册项追加到目录并返回当前目录；不会立即执行注册。
        /// </summary>
        /// <exception cref="InvalidOperationException">目录中已有相同标识。</exception>
        public SnapshotRegistryCatalog Add(IIdentifiedSnapshotRegistry registry)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));

            if (_byId.ContainsKey(registry.RegistryId))
            {
                throw new InvalidOperationException($"Snapshot registry already exists: registryId='{registry.RegistryId}'");
            }

            _byId.Add(registry.RegistryId, registry);
            _registries.Add(registry);
            return this;
        }

        /// <summary>
        /// 将标识与注册委托封装成一项追加到目录，沿用标识唯一性约束。
        /// </summary>
        public SnapshotRegistryCatalog Add(
            string registryId,
            Action<ISnapshotDecoderRegistry, ISnapshotDecoderRegistry, ISnapshotPipelineStageRegistry, ISnapshotCmdHandlerRegistry> register)
        {
            return Add(SnapshotRoutingBuilder.From(registryId, register));
        }

        /// <summary>
        /// 按标识精确查找；标识为空引用或未注册时返回假并输出空引用。
        /// </summary>
        public bool TryGet(string registryId, out IIdentifiedSnapshotRegistry registry)
        {
            if (registryId == null)
            {
                registry = null;
                return false;
            }

            return _byId.TryGetValue(registryId, out registry);
        }
    }
}

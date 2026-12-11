using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 按键 ID 登记元数据，并拒绝同一 ID 对应不同名称。
    /// </summary>
    public sealed class BlackboardKeyRegistry
    {
        private readonly Dictionary<int, BlackboardKeyMeta> _byId = new Dictionary<int, BlackboardKeyMeta>();

        /// <summary>
        /// 写入键元数据；零 ID、空名称或与已登记名称冲突时拒绝。
        /// </summary>
        public void Register(in BlackboardKeyMeta meta)
        {
            if (meta.Id == 0) throw new ArgumentOutOfRangeException(nameof(meta.Id), "id must not be 0");
            if (string.IsNullOrEmpty(meta.Name)) throw new ArgumentException("name is null or empty", nameof(meta));

            if (_byId.TryGetValue(meta.Id, out var existing))
            {
                if (!string.Equals(existing.Name, meta.Name, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"BlackboardKeyRegistry collision: '{existing.Name}' and '{meta.Name}' => {meta.Id}");
                }
            }

            _byId[meta.Id] = meta;
        }

        /// <summary>
        /// 按键 ID 查询已登记元数据；不额外检查名称或访问权限。
        /// </summary>
        public bool TryGet(int keyId, out BlackboardKeyMeta meta)
        {
            return _byId.TryGetValue(keyId, out meta);
        }

        /// <summary>
        /// 要求键 ID 已登记；提供非空名称时也必须匹配登记名称。
        /// </summary>
        public bool TryValidate(in BlackboardKeyRef keyRef, out BlackboardKeyMeta meta)
        {
            if (!_byId.TryGetValue(keyRef.Id, out meta)) return false;

            if (!string.IsNullOrEmpty(keyRef.Name) && !string.Equals(meta.Name, keyRef.Name, StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }
    }
}

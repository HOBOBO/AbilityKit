using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 按类型分别存储黑板值，键声明与数据独立。直接读写不检查声明或权限；
    /// 需要强制写入契约的调用方应走 BlackboardMutation 等校验入口。
    /// </summary>
    public sealed class DictionaryBlackboard : IBlackboard, IBlackboardSchema, IBlackboardSnapshotParticipant
    {
        private readonly Dictionary<int, BlackboardKeySchema> _schema;
        private readonly Dictionary<int, int> _ints;

        private readonly Dictionary<int, bool> _bools;
        private readonly Dictionary<int, float> _floats;
        private readonly Dictionary<int, double> _doubles;
        private readonly Dictionary<int, string> _strings;

        /// <summary>
        /// 创建空黑板；容量用于预分配，不限制键数，负数无效。
        /// </summary>
        public DictionaryBlackboard(int capacity = 16)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _schema = new Dictionary<int, BlackboardKeySchema>(capacity);
            _ints = new Dictionary<int, int>(capacity);
            _bools = new Dictionary<int, bool>(capacity);
            _floats = new Dictionary<int, float>(capacity);
            _doubles = new Dictionary<int, double>(capacity);
            _strings = new Dictionary<int, string>(capacity);
        }

        /// <summary>
        /// 新增或覆盖键声明，不会转换或清除已有值；零键和未知类型无效。
        /// </summary>
        public void DefineKey(int keyId, BlackboardKeyType type, bool canRead = true, bool canWrite = true)
        {
            if (keyId == 0) throw new ArgumentOutOfRangeException(nameof(keyId));
            if (type == BlackboardKeyType.Unknown) throw new ArgumentOutOfRangeException(nameof(type));
            _schema[keyId] = new BlackboardKeySchema(type, canRead, canWrite);
        }

        /// <summary>
        /// 查询独立的键声明；有存储值不意味着已经声明。
        /// </summary>
        public bool TryGetKeySchema(int keyId, out BlackboardKeySchema schema)
        {
            return _schema.TryGetValue(keyId, out schema);
        }

        /// <summary>
        /// 只读取整数槽，不做跨类型转换。
        /// </summary>
        public bool TryGetInt(int keyId, out int value)
        {
            return _ints.TryGetValue(keyId, out value);
        }

        /// <summary>
        /// 写入或覆盖整数槽，不改变键声明或其他类型槽。
        /// </summary>
        public void SetInt(int keyId, int value)
        {
            _ints[keyId] = value;
        }

        /// <summary>
        /// 只读取布尔槽，不把数值解释为布尔值。
        /// </summary>
        public bool TryGetBool(int keyId, out bool value)
        {
            return _bools.TryGetValue(keyId, out value);
        }

        /// <summary>
        /// 写入或覆盖布尔槽，不改变键声明或其他类型槽。
        /// </summary>
        public void SetBool(int keyId, bool value)
        {
            _bools[keyId] = value;
        }

        /// <summary>
        /// 只读取单精度槽，不将其他槽中的数值缩窄。
        /// </summary>
        public bool TryGetFloat(int keyId, out float value)
        {
            return _floats.TryGetValue(keyId, out value);
        }

        /// <summary>
        /// 写入或覆盖单精度槽，不改变键声明或其他类型槽。
        /// </summary>
        public void SetFloat(int keyId, float value)
        {
            _floats[keyId] = value;
        }

        /// <summary>
        /// 依次查找双精度、单精度、整数和布尔槽；布尔值转换为一或零。
        /// 所有槽均未命中时返回 false 并输出零。
        /// </summary>
        public bool TryGetDouble(int keyId, out double value)
        {
            if (_doubles.TryGetValue(keyId, out value)) return true;

            if (_floats.TryGetValue(keyId, out var f))
            {
                value = f;
                return true;
            }

            if (_ints.TryGetValue(keyId, out var i))
            {
                value = i;
                return true;
            }

            if (_bools.TryGetValue(keyId, out var b))
            {
                value = b ? 1d : 0d;
                return true;
            }

            value = 0d;
            return false;
        }

        /// <summary>
        /// 写入或覆盖双精度槽，不清除低精度槽中的同键值。
        /// </summary>
        public void SetDouble(int keyId, double value)
        {
            _doubles[keyId] = value;
        }

        /// <summary>
        /// 只读取字符串槽；存入的空引用也算命中。
        /// </summary>
        public bool TryGetString(int keyId, out string value)
        {
            return _strings.TryGetValue(keyId, out value);
        }

        /// <summary>
        /// 写入或覆盖字符串槽；写入空引用不是移除键。
        /// </summary>
        public void SetString(int keyId, string value)
        {
            _strings[keyId] = value;
        }

        /// <summary>
        /// 清空目标列表后复制整数槽，不保证排序；空目标不执行操作。
        /// </summary>
        public void CopyIntsTo(List<KeyValuePair<int, int>> list)
        {
            if (list == null) return;
            list.Clear();
            foreach (var kv in _ints)
            {
                list.Add(kv);
            }
        }

        /// <summary>
        /// 清除各类型的值，但保留键声明与读写标志。
        /// </summary>
        public void Clear()
        {
            _ints.Clear();
            _bools.Clear();
            _floats.Clear();
            _doubles.Clear();
            _strings.Clear();
        }

        /// <summary>
        /// 按键 ID 升序捕获声明中的键，未赋值键也保留条目。
        /// 不读取未声明值，不使用数值读取的跨类型回退。
        /// </summary>
        public bool TryCaptureSnapshot(int boardId, out BlackboardSnapshotBoard snapshot, out string error)
        {
            snapshot = new BlackboardSnapshotBoard { BoardId = boardId };
            foreach (var schemaPair in _schema)
            {
                var entry = BlackboardSnapshotEntry.Missing(schemaPair.Key, schemaPair.Value.Type);
                switch (schemaPair.Value.Type)
                {
                    case BlackboardKeyType.Int:
                        if (_ints.TryGetValue(schemaPair.Key, out var intValue))
                        {
                            entry.HasValue = true;
                            entry.ValueKind = BlackboardSnapshotValueKind.Int;
                            entry.IntValue = intValue;
                        }
                        break;
                    case BlackboardKeyType.Bool:
                        if (_bools.TryGetValue(schemaPair.Key, out var boolValue))
                        {
                            entry.HasValue = true;
                            entry.ValueKind = BlackboardSnapshotValueKind.Bool;
                            entry.BoolValue = boolValue;
                        }
                        break;
                    case BlackboardKeyType.Float:
                        if (_floats.TryGetValue(schemaPair.Key, out var floatValue))
                        {
                            entry.HasValue = true;
                            entry.ValueKind = BlackboardSnapshotValueKind.Float;
                            entry.FloatValue = floatValue;
                        }
                        break;
                    case BlackboardKeyType.Double:
                        if (_doubles.TryGetValue(schemaPair.Key, out var doubleValue))
                        {
                            entry.HasValue = true;
                            entry.ValueKind = BlackboardSnapshotValueKind.Double;
                            entry.DoubleValue = doubleValue;
                        }
                        break;
                    case BlackboardKeyType.String:
                        if (_strings.TryGetValue(schemaPair.Key, out var stringValue))
                        {
                            entry.HasValue = true;
                            entry.ValueKind = BlackboardSnapshotValueKind.String;
                            entry.StringValue = stringValue;
                        }
                        break;
                    default:
                        error = $"Blackboard key type {schemaPair.Value.Type} cannot be snapshotted. keyId={schemaPair.Key}.";
                        snapshot = null;
                        return false;
                }
                snapshot.Entries.Add(entry);
            }
            snapshot.Entries.Sort((left, right) => left.KeyId.CompareTo(right.KeyId));
            error = null;
            return true;
        }

        /// <summary>
        /// 只校验，不改写当前值；要求快照键与全部声明一一对应，且声明类型和值类型一致。
        /// </summary>
        public bool ValidateSnapshot(BlackboardSnapshotBoard snapshot, out string error)
        {
            if (snapshot == null)
            {
                error = "Blackboard snapshot board is required.";
                return false;
            }
            var seen = new HashSet<int>();
            var entries = snapshot.Entries ?? new List<BlackboardSnapshotEntry>();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!seen.Add(entry.KeyId))
                {
                    error = $"Blackboard snapshot contains duplicate keyId={entry.KeyId}.";
                    return false;
                }
                if (!_schema.TryGetValue(entry.KeyId, out var schema))
                {
                    error = $"Blackboard snapshot references unknown keyId={entry.KeyId}.";
                    return false;
                }
                if (schema.Type != entry.Type)
                {
                    error = $"Blackboard snapshot type mismatch. keyId={entry.KeyId} schema={schema.Type} snapshot={entry.Type}.";
                    return false;
                }
                if (!entry.HasValue) continue;
                var expectedKind = ToSnapshotValueKind(schema.Type);
                if (entry.ValueKind != expectedKind)
                {
                    error = $"Blackboard snapshot value kind mismatch. keyId={entry.KeyId} expected={expectedKind} actual={entry.ValueKind}.";
                    return false;
                }
            }
            foreach (var schemaPair in _schema)
            {
                if (!seen.Contains(schemaPair.Key))
                {
                    error = $"Blackboard snapshot is missing keyId={schemaPair.Key}.";
                    return false;
                }
            }
            error = null;
            return true;
        }

        /// <summary>
        /// 先校验，再以快照替换所有值，保留已有声明。
        /// 未赋值条目不会写入默认值；此前未声明的存储值也会被清除。
        /// </summary>
        public bool TryRestoreSnapshot(BlackboardSnapshotBoard snapshot, out string error)
        {
            if (!ValidateSnapshot(snapshot, out error)) return false;
            Clear();
            var entries = snapshot.Entries ?? new List<BlackboardSnapshotEntry>();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!entry.HasValue) continue;
                switch (entry.ValueKind)
                {
                    case BlackboardSnapshotValueKind.Int: _ints[entry.KeyId] = entry.IntValue; break;
                    case BlackboardSnapshotValueKind.Bool: _bools[entry.KeyId] = entry.BoolValue; break;
                    case BlackboardSnapshotValueKind.Float: _floats[entry.KeyId] = entry.FloatValue; break;
                    case BlackboardSnapshotValueKind.Double: _doubles[entry.KeyId] = entry.DoubleValue; break;
                    case BlackboardSnapshotValueKind.String: _strings[entry.KeyId] = entry.StringValue; break;
                    default:
                        error = $"Blackboard snapshot value kind {entry.ValueKind} is not supported.";
                        return false;
                }
            }
            error = null;
            return true;
        }

        private static BlackboardSnapshotValueKind ToSnapshotValueKind(BlackboardKeyType type)
        {
            switch (type)
            {
                case BlackboardKeyType.Int: return BlackboardSnapshotValueKind.Int;
                case BlackboardKeyType.Bool: return BlackboardSnapshotValueKind.Bool;
                case BlackboardKeyType.Float: return BlackboardSnapshotValueKind.Float;
                case BlackboardKeyType.Double: return BlackboardSnapshotValueKind.Double;
                case BlackboardKeyType.String: return BlackboardSnapshotValueKind.String;
                default: throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported Blackboard type.");
            }
        }
    }
}

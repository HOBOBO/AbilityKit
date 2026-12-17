using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Blackboard
{
    using AbilityKit.BehaviorTree.Definition;

    /// <summary>
    /// 按固定键声明保存行为树实例的值，并记录各键的变化版本，供条件节点检查依赖是否变化。
    /// 键名按序号比较，读写时不在值类型之间转换。
    /// </summary>
    public sealed class Blackboard
    {
        private readonly BlackboardSchema _schema;
        private readonly Dictionary<string, int> _slots;
        private readonly bool[] _bools;
        private readonly long[] _int64s;
        private readonly long[] _fixedRaw;
        private readonly string?[] _strings;
        private readonly ulong[] _keyVersions;
        private ulong _version;

        private Blackboard(BlackboardSchema schema)
        {
            _schema = CloneSchema(schema);
            _slots = new Dictionary<string, int>(_schema.Keys.Count, StringComparer.Ordinal);
            _bools = new bool[_schema.Keys.Count];
            _int64s = new long[_schema.Keys.Count];
            _fixedRaw = new long[_schema.Keys.Count];
            _strings = new string?[_schema.Keys.Count];
            _keyVersions = new ulong[_schema.Keys.Count];

            for (var i = 0; i < _schema.Keys.Count; i++)
            {
                _slots.Add(_schema.Keys[i].Name, i);
            }
        }

        /// <summary>
        /// 返回当前键声明及其默认值的深副本；修改副本不会改变黑板。
        /// </summary>
        public BlackboardSchema Schema => CloneSchema(_schema);

        /// <summary>
        /// 黑板的全局变化版本。每个逻辑值实际变化的槽位使版本推进一次；等值写入不推进。
        /// 初始版本为零，计数回绕时跳过零。
        /// </summary>
        public ulong Version => _version;

        /// <summary>
        /// 根据键声明的副本创建黑板，只应用类型与键声明一致的默认值。
        /// 未应用默认值的槽位保持其类型的初始值；初始化不推进变化版本。
        /// </summary>
        /// <exception cref="ArgumentException">存在重复键名。</exception>
        public static Blackboard Create(BlackboardSchema schema)
        {
            var blackboard = new Blackboard(schema);
            blackboard.ApplyDefaults();
            return blackboard;
        }

        /// <summary>
        /// 读取已声明的布尔键。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是布尔类型。</exception>
        public bool GetBool(string key) => _bools[SlotOf(key, ValueType.Bool)];

        /// <summary>
        /// 读取已声明的六十四位整数键。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是六十四位整数类型。</exception>
        public long GetInt64(string key) => _int64s[SlotOf(key, ValueType.Int64)];

        /// <summary>
        /// 根据槽位的原始编码读取定点数。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是定点数类型。</exception>
        public Fixed64 GetFixed64(string key) => Fixed64.FromRaw(_fixedRaw[SlotOf(key, ValueType.Fixed64)]);

        /// <summary>
        /// 读取已声明的字符串键；空引用按空字符串返回。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是字符串类型。</exception>
        public string GetString(string key) => _strings[SlotOf(key, ValueType.String)] ?? "";

        /// <summary>
        /// 尝试读取布尔值；键未声明或类型不匹配时返回失败，并输出 <see langword="false"/>。
        /// </summary>
        public bool TryGetBool(string key, out bool value)
        {
            if (_slots.TryGetValue(key, out var slot) && _schema.Keys[slot].Type == ValueType.Bool)
            {
                value = _bools[slot];
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>
        /// 尝试读取六十四位整数；键未声明或类型不匹配时返回失败，并输出零。
        /// </summary>
        public bool TryGetInt64(string key, out long value)
        {
            if (_slots.TryGetValue(key, out var slot) && _schema.Keys[slot].Type == ValueType.Int64)
            {
                value = _int64s[slot];
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>
        /// 尝试读取定点数；键未声明或类型不匹配时返回失败，并输出定点零值。
        /// </summary>
        public bool TryGetFixed64(string key, out Fixed64 value)
        {
            if (_slots.TryGetValue(key, out var slot) && _schema.Keys[slot].Type == ValueType.Fixed64)
            {
                value = Fixed64.FromRaw(_fixedRaw[slot]);
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>
        /// 尝试读取字符串；键未声明或类型不匹配时返回失败，并输出空字符串。
        /// 已声明的字符串键即使保存空引用也读取成功，输出值同样为空字符串。
        /// </summary>
        public bool TryGetString(string key, out string value)
        {
            if (_slots.TryGetValue(key, out var slot) && _schema.Keys[slot].Type == ValueType.String)
            {
                value = _strings[slot] ?? "";
                return true;
            }
            value = "";
            return false;
        }

        /// <summary>
        /// 返回该键最近一次值变化时的全局版本；自创建以来未变化时返回零。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        public ulong GetKeyVersion(string key)
        {
            if (!_slots.TryGetValue(key, out var slot))
                throw new KeyNotFoundException($"BT blackboard key '{key}' is not declared in the tree schema.");
            return _keyVersions[slot];
        }

        /// <summary>
        /// 写入已声明的布尔键；值不变时不推进版本。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是布尔类型。</exception>
        public void SetBool(string key, bool value)
        {
            var slot = SlotOf(key, ValueType.Bool);
            if (_bools[slot] == value) return;
            _bools[slot] = value;
            MarkChanged(slot);
        }

        /// <summary>
        /// 写入已声明的六十四位整数键；值不变时不推进版本。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是六十四位整数类型。</exception>
        public void SetInt64(string key, long value)
        {
            var slot = SlotOf(key, ValueType.Int64);
            if (_int64s[slot] == value) return;
            _int64s[slot] = value;
            MarkChanged(slot);
        }

        /// <summary>
        /// 将定点数按原始编码写入；编码不变时不推进版本。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是定点数类型。</exception>
        public void SetFixed64(string key, Fixed64 value)
        {
            var slot = SlotOf(key, ValueType.Fixed64);
            if (_fixedRaw[slot] == value.RawValue) return;
            _fixedRaw[slot] = value.RawValue;
            MarkChanged(slot);
        }

        /// <summary>
        /// 写入已声明的字符串键；将空引用视为空字符串，按序号比较值是否变化。
        /// </summary>
        /// <exception cref="KeyNotFoundException">键未声明。</exception>
        /// <exception cref="InvalidOperationException">键不是字符串类型。</exception>
        public void SetString(string key, string value)
        {
            var slot = SlotOf(key, ValueType.String);
            value ??= "";
            if (string.Equals(_strings[slot] ?? "", value, StringComparison.Ordinal)) return;
            _strings[slot] = value;
            MarkChanged(slot);
        }

        /// <summary>
        /// 按键声明顺序复制键名、类型和各类型值列表，不捕获变化版本。
        /// 返回的列表独立于黑板；修改快照不会直接改变黑板值。
        /// </summary>
        public BlackboardValueSnapshot CaptureValues()
        {
            var snapshot = new BlackboardValueSnapshot();
            foreach (var key in _schema.Keys)
            {
                snapshot.KeyNames.Add(key.Name);
                snapshot.KeyTypes.Add(key.Type);
            }
            snapshot.BoolValues.AddRange(_bools);
            snapshot.Int64Values.AddRange(_int64s);
            snapshot.Fixed64RawValues.AddRange(_fixedRaw);
            snapshot.StringValues.AddRange(_strings!);
            return snapshot;
        }

        /// <summary>
        /// 在校验列表长度及每个位置的键名和类型后，恢复到当前黑板；空快照不执行任何操作。
        /// 不回写版本计数；每个逻辑值实际变化的键按本实例的版本规则标记为已变化。
        /// </summary>
        /// <exception cref="InvalidOperationException">快照布局与当前键声明不匹配。</exception>
        public void RestoreValues(BlackboardValueSnapshot snapshot)
        {
            if (snapshot == null) return;
            RestoreValuesCore(snapshot);
        }

        private int SlotOf(string key, ValueType expected)
        {
            if (!_slots.TryGetValue(key, out var slot))
                throw new KeyNotFoundException($"BT blackboard key '{key}' is not declared in the tree schema.");

            var actual = _schema.Keys[slot].Type;
            if (actual != expected)
                throw new InvalidOperationException(
                    $"BT blackboard key '{key}' is declared as {actual}, accessed as {expected}.");

            return slot;
        }

        private void ApplyDefaults()
        {
            for (var i = 0; i < _schema.Keys.Count; i++)
            {
                var key = _schema.Keys[i];
                if (key.Default == null) continue;
                if (key.Default.Type != key.Type) continue;
                switch (key.Type)
                {
                    case ValueType.Bool:
                        _bools[i] = key.Default.BoolValue;
                        break;
                    case ValueType.Int64:
                        _int64s[i] = key.Default.Int64Value;
                        break;
                    case ValueType.Fixed64:
                        _fixedRaw[i] = key.Default.Fixed64Raw;
                        break;
                    case ValueType.String:
                        _strings[i] = key.Default.StringValue;
                        break;
                }
            }
        }

        private void RestoreValuesCore(BlackboardValueSnapshot snapshot)
        {
            ValidateValues(snapshot);

            for (var i = 0; i < _schema.Keys.Count; i++)
            {
                var changed = _schema.Keys[i].Type switch
                {
                    ValueType.Bool => _bools[i] != snapshot.BoolValues[i],
                    ValueType.Int64 => _int64s[i] != snapshot.Int64Values[i],
                    ValueType.Fixed64 => _fixedRaw[i] != snapshot.Fixed64RawValues[i],
                    ValueType.String => !string.Equals(
                        _strings[i] ?? "", snapshot.StringValues[i] ?? "", StringComparison.Ordinal),
                    _ => false,
                };

                _bools[i] = snapshot.BoolValues[i];
                _int64s[i] = snapshot.Int64Values[i];
                _fixedRaw[i] = snapshot.Fixed64RawValues[i];
                _strings[i] = snapshot.StringValues[i];
                if (changed) MarkChanged(i);
            }
        }

        private void MarkChanged(int slot)
        {
            _version = unchecked(_version + 1);
            if (_version == 0) _version = 1;
            _keyVersions[slot] = _version;
        }

        /// <summary>
        /// 校验快照列表长度及键名、类型和顺序，不修改当前黑板。
        /// </summary>
        internal void ValidateValues(BlackboardValueSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.KeyNames.Count != _schema.Keys.Count)
                throw new InvalidOperationException("BT blackboard snapshot key count does not match the schema.");
            if (snapshot.KeyTypes.Count != _schema.Keys.Count
                || snapshot.BoolValues.Count != _schema.Keys.Count
                || snapshot.Int64Values.Count != _schema.Keys.Count
                || snapshot.Fixed64RawValues.Count != _schema.Keys.Count
                || snapshot.StringValues.Count != _schema.Keys.Count)
            {
                throw new InvalidOperationException("BT blackboard snapshot value array count does not match the schema.");
            }

            for (var i = 0; i < snapshot.KeyNames.Count; i++)
            {
                if (!string.Equals(snapshot.KeyNames[i], _schema.Keys[i].Name, StringComparison.Ordinal)
                    || snapshot.KeyTypes[i] != _schema.Keys[i].Type)
                    throw new InvalidOperationException("BT blackboard snapshot keys do not match the schema.");
            }
        }

        private static BlackboardSchema CloneSchema(BlackboardSchema schema)
        {
            var clone = new BlackboardSchema();
            foreach (var key in schema.Keys)
            {
                clone.Keys.Add(new BlackboardKeyDefinition
                {
                    Name = key.Name,
                    Type = key.Type,
                    Default = key.Default == null ? null : TreeDefinition.CloneValue(key.Default),
                });
            }
            return clone;
        }
    }
}

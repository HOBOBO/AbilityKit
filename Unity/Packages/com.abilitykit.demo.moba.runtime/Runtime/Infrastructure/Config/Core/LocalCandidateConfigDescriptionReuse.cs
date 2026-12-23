using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Config;
using AbilityKit.Demo.Moba.Config.BattleDemo;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Config.Core
{
    /// <summary>
    /// 显式本地状态同步试点。一次录制或会话持有一个版本，只在模拟线程使用；
    /// 每次装配仍走配置组提交并创建独立的 DTO、运行表和数据库。
    /// </summary>
    internal sealed class LocalCandidateConfigDescriptionReuse : IDisposable
    {
        internal const int MaxEntries = 256;
        internal const int MaxPayloadBytes = 8 * 1024 * 1024;
        private static readonly string[] Tables = MobaRuntimeConfigTableRegistry.Tables.Select(table => table.FilePath).ToArray();
        private readonly int _entryLimit;
        private readonly int _payloadLimit;
        private readonly bool _reuseParsedValues;
        private readonly bool _compileWriters;
        private ResourceVersion _version;
        private bool _disposed;
        private bool _loading;

        internal LocalCandidateConfigDescriptionReuse(int entryLimit = MaxEntries, int payloadLimit = MaxPayloadBytes)
            : this(entryLimit, payloadLimit, true) { }

        internal LocalCandidateConfigDescriptionReuse(int entryLimit, int payloadLimit, bool reuseParsedValues,
            bool compileWriters = false)
        {
            if (entryLimit < 1 || entryLimit > MaxEntries) throw new ArgumentOutOfRangeException(nameof(entryLimit));
            if (payloadLimit < 1 || payloadLimit > MaxPayloadBytes) throw new ArgumentOutOfRangeException(nameof(payloadLimit));
            _entryLimit = entryLimit;
            _payloadLimit = payloadLimit;
            _reuseParsedValues = reuseParsedValues;
            _compileWriters = compileWriters;
        }

        internal int Hits { get; private set; }
        internal int Fallbacks { get; private set; }
        internal long LastVerificationTicks { get; private set; }
        internal long LastDecodeTicks { get; private set; }
        internal long LastLoadTicks { get; private set; }
        internal long LastFreezeTicks { get; private set; }
        internal long LastMaterializeTicks { get; private set; }
        internal int ValueHits { get; private set; }
        internal int CompiledWriterCount => _version?.Codec?.CompiledWriterCount ?? 0;
        internal int UnsupportedTables { get; private set; }
        internal string LastUnsupportedType { get; private set; }
        internal long RetainedPayloadBytes => _version?.PayloadBytes ?? 0;
        internal bool HasRetainedVersion => _version != null;

        /// <summary>
        /// 为单个候选绑定其自身的资源加载器；试点不跨装配保留加载器。
        /// </summary>
        internal IMobaConfigLoadProfile CreateProfile(ITextAssetLoader assets) => new CandidateProfile(this, assets);

        /// <summary>
        /// 结束试点并释放版本；仍存活的候选装配入口改走原路径。
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            _version = null;
        }

        /// <summary>
        /// 将独立配置组交给当前装配者覆盖并提交。描述在业务覆盖前封存，
        /// 不保留回调、配方 DTO 或数据库；资源变化和容量超限沿原路径处理。
        /// </summary>
        internal void Load(ITextAssetLoader assets, Action<IReadOnlyList<IConfigGroup>> load)
        {
            if (assets == null) throw new ArgumentNullException(nameof(assets));
            if (load == null) throw new ArgumentNullException(nameof(load));
            if (_loading)
            {
                load(MobaLubanConfigGroups.Create(assets, Tables));
                return;
            }
            Hits = Fallbacks = 0;
            LastVerificationTicks = 0;
            LastDecodeTicks = LastLoadTicks = 0;
            LastFreezeTicks = LastMaterializeTicks = 0;
            ValueHits = UnsupportedTables = 0;
            LastUnsupportedType = null;
            if (_disposed || JsonConvert.DefaultSettings != null)
            {
                _version = null;
                load(MobaLubanConfigGroups.Create(assets, Tables));
                return;
            }

            _loading = true;
            var resources = _version;
            _version = null;
            try
            {
                if (resources != null)
                {
                    var started = Stopwatch.GetTimestamp();
                    bool matches;
                    try { matches = resources.Matches(assets); }
                    catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        LastVerificationTicks = Stopwatch.GetTimestamp() - started;
                        load(MobaLubanConfigGroups.Create(assets, Tables));
                        return;
                    }
                    LastVerificationTicks = Stopwatch.GetTimestamp() - started;
                    if (!matches) resources = null;
                }
                resources ??= new ResourceVersion(_entryLimit, _payloadLimit, _reuseParsedValues, _compileWriters);
                resources.BeginRead(assets);
                var groups = MobaLubanConfigGroups.Create(resources, Tables).ToArray();
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = groups[index];
                    groups[index] = new ConfigGroup(group.Name, group.Loader,
                        new DescriptionDeserializer(group.Deserializer, resources, this), group.Tables.ToArray());
                }
                var loadStarted = Stopwatch.GetTimestamp();
                try { load(groups); }
                finally { LastLoadTicks = Stopwatch.GetTimestamp() - loadStarted; }
                if (!_disposed && resources.Retainable && JsonConvert.DefaultSettings == null) _version = resources;
            }
            finally
            {
                resources?.EndRead();
                _loading = false;
            }
        }

        private sealed class CandidateProfile : IMobaConfigLoadProfile
        {
            private readonly LocalCandidateConfigDescriptionReuse _owner;
            private readonly ITextAssetLoader _assets;

            internal CandidateProfile(LocalCandidateConfigDescriptionReuse owner, ITextAssetLoader assets)
            {
                _owner = owner;
                _assets = assets;
            }

            public string Name => "LubanGroups";
            public void Load(MobaConfigDatabase database) => _owner.Load(_assets, database.LoadFromGroups);
            public void Load(MobaConfigDatabase database, IMobaConfigLoadPipeline pipeline) => Load(database);
        }

        /// <summary>
        /// 封存配置组实际读取的项目，包括未找到的回退路径和跨表依赖。
        /// 私有资源副本只用于逐项核对与保持本次读取一致，不向世界交付共享引用。
        /// </summary>
        private sealed class ResourceVersion : ITextAssetLoader
        {
            private readonly int _entryLimit;
            private readonly int _payloadLimit;
            private long _payload;
            private int _nodes;
            private object[] _copies = Array.Empty<object>();
            private bool[] _visiting = Array.Empty<bool>();
            private ITextAssetLoader _source;
            private bool _sealed;
            private readonly Dictionary<string, string> _text = new(StringComparer.Ordinal);
            private readonly Dictionary<string, byte[]> _binary = new(StringComparer.Ordinal);
            internal Dictionary<Type, string> Descriptions { get; } = new();
            internal Dictionary<Type, LocalCandidateConfigValueCodec.Template> Values { get; } = new();
            internal LocalCandidateConfigValueCodec Codec { get; }
            internal bool Retainable { get; private set; } = true;
            internal long PayloadBytes => _payload;
            internal void Invalidate() => Retainable = false;

            internal ResourceVersion(int entryLimit, int payloadLimit, bool reuseParsedValues, bool compileWriters)
            {
                _entryLimit = entryLimit;
                _payloadLimit = payloadLimit;
                if (reuseParsedValues) Codec = new LocalCandidateConfigValueCodec(ReservePayload, compileWriters);
            }

            internal void BeginRead(ITextAssetLoader source) => _source = source;
            internal void EndRead() { _source = null; _sealed = true; }

            internal bool Matches(ITextAssetLoader source)
            {
                foreach (var entry in _text)
                    if (!string.Equals(entry.Value, source.TryLoadText(entry.Key, out var text) ? text : null, StringComparison.Ordinal))
                        return false;
                foreach (var entry in _binary)
                {
                    var current = source.TryLoadBytes(entry.Key, out var data) ? data : null;
                    if (entry.Value == null ? current != null : current == null || !entry.Value.AsSpan().SequenceEqual(current))
                        return false;
                }
                return true;
            }

            public bool TryLoadText(string path, out string text)
            {
                if (_text.TryGetValue(path, out text)) return text != null;
                var found = _source.TryLoadText(path, out text);
                if (ReserveRead(path, (text?.Length ?? 0) * 2L)) _text.Add(path, found ? text : null);
                return found;
            }

            public bool TryLoadBytes(string path, out byte[] bytes)
            {
                if (_binary.TryGetValue(path, out var stored))
                {
                    bytes = stored == null ? null : (byte[])stored.Clone();
                    return bytes != null;
                }
                var found = _source.TryLoadBytes(path, out bytes);
                if (ReserveRead(path, bytes?.LongLength ?? 0))
                    _binary.Add(path, found && bytes != null ? (byte[])bytes.Clone() : null);
                return found;
            }

            internal void SaveDescription(Type type, string description)
            {
                if (Reserve(description.Length * 2L)) Descriptions.Add(type, description);
            }

            internal void EvictDescription(Type type, string description)
            {
                Descriptions.Remove(type);
                _payload -= description.Length * 2L;
            }

            internal LocalCandidateConfigValueCodec.FreezeResult SaveValues(Type type, Array rows)
            {
                if (!Retainable || Codec == null) return LocalCandidateConfigValueCodec.FreezeResult.Unsupported;
                var result = Codec.Freeze(rows, type, LocalCandidateConfigValueCodec.MaxNodes - _nodes, out var template);
                if (result == LocalCandidateConfigValueCodec.FreezeResult.Limit) Retainable = false;
                if (result == LocalCandidateConfigValueCodec.FreezeResult.Success && Reserve(template.PayloadBytes))
                {
                    Values.Add(type, template);
                    _nodes = checked(_nodes + template.NodeCount);
                }
                return result;
            }

            internal Array Materialize(LocalCandidateConfigValueCodec.Template template, Type type)
            {
                var count = template.NodeCount;
                if (count > _copies.Length)
                {
                    var extra = checked((count - _copies.Length) * 16L + (_copies.Length == 0 ? 128L : 0L));
                    if (!Retainable || !ReservePayload(extra)) return template.Materialize(type);
                    _copies = new object[count];
                    _visiting = new bool[count];
                }
                return template.Materialize(type, _copies, _visiting);
            }

            internal void EvictValues(Type type, LocalCandidateConfigValueCodec.Template template)
            {
                Values.Remove(type);
                _nodes -= template.NodeCount;
                _payload -= template.PayloadBytes;
            }

            private bool ReserveRead(string path, long size)
            {
                if (_sealed) Retainable = false;
                return Reserve(path.Length * 2L + size);
            }

            private bool Reserve(long payload)
            {
                if (!Retainable) return false;
                if (_text.Count + _binary.Count + Descriptions.Count + Values.Count >= _entryLimit)
                {
                    Retainable = false;
                    return false;
                }
                return ReservePayload(payload);
            }

            private bool ReservePayload(long payload)
            {
                if (!Retainable) return false;
                if (payload < 0 || payload > _payloadLimit - _payload) { Retainable = false; return false; }
                _payload = checked(_payload + payload);
                return true;
            }
        }

        private sealed class DescriptionDeserializer : ConfigGroupDeserializerBase
        {
            private readonly IConfigGroupDeserializer _inner;
            private readonly ResourceVersion _resources;
            private readonly LocalCandidateConfigDescriptionReuse _owner;

            internal DescriptionDeserializer(IConfigGroupDeserializer inner, ResourceVersion resources,
                LocalCandidateConfigDescriptionReuse owner)
            {
                _inner = inner;
                _resources = resources;
                _owner = owner;
            }

            public override Array DeserializeFromBytes(byte[] bytes, Type dtoType)
            {
                return Read(dtoType, () => ReadBytes(bytes, dtoType), () => _inner.DeserializeFromBytes(bytes, dtoType));
            }

            private Array Read(Type type, Func<Array> decode, Func<Array> original)
            {
                if (JsonConvert.DefaultSettings != null)
                {
                    _resources.Invalidate();
                    return Decode(original);
                }
                if (_resources.Retainable && _resources.Values.TryGetValue(type, out var template))
                {
                    var started = Stopwatch.GetTimestamp();
                    try
                    {
                        var rows = _resources.Materialize(template, type);
                        _owner.Hits++;
                        _owner.ValueHits++;
                        return rows;
                    }
                    catch (LocalCandidateConfigValueCodec.IntegrityException)
                    {
                        _resources.EvictValues(type, template);
                        _owner.Fallbacks++;
                    }
                    finally { _owner.LastMaterializeTicks += Stopwatch.GetTimestamp() - started; }
                    return Decode(original);
                }
                var fresh = Decode(decode);
                if (_resources.Retainable && _resources.Codec != null)
                {
                    var started = Stopwatch.GetTimestamp();
                    try
                    {
                        if (_resources.SaveValues(type, fresh) == LocalCandidateConfigValueCodec.FreezeResult.Unsupported)
                        {
                            _owner.UnsupportedTables++;
                            _owner.LastUnsupportedType = type.FullName;
                        }
                    }
                    finally { _owner.LastFreezeTicks += Stopwatch.GetTimestamp() - started; }
                    if (_resources.Retainable && _resources.Values.TryGetValue(type, out var frozen))
                    {
                        var materializeStarted = Stopwatch.GetTimestamp();
                        try { return _resources.Materialize(frozen, type); }
                        finally { _owner.LastMaterializeTicks += Stopwatch.GetTimestamp() - materializeStarted; }
                    }
                }
                return fresh;
            }

            private Array Decode(Func<Array> read)
            {
                var started = Stopwatch.GetTimestamp();
                try { return read(); }
                finally { _owner.LastDecodeTicks += Stopwatch.GetTimestamp() - started; }
            }

            private Array ReadBytes(byte[] bytes, Type dtoType)
            {
                var binary = (MobaLubanBinaryGroupDeserializer)_inner;
                if (_resources.Retainable && _resources.Descriptions.TryGetValue(dtoType, out var description))
                {
                    try
                    {
                        var rows = CreateRows(description, dtoType);
                        _owner.Hits++;
                        return rows;
                    }
                    catch (Exception error) when (error is JsonException ||
                        error is InvalidOperationException { InnerException: JsonException })
                    {
                        _resources.EvictDescription(dtoType, description);
                        _owner.Fallbacks++;
                        return binary.DeserializeFromBytes(bytes, dtoType);
                    }
                }
                if (!_resources.Retainable) return binary.DeserializeFromBytes(bytes, dtoType);
                description = binary.DescribeTable(bytes, dtoType);
                var freshRows = CreateRows(description, dtoType);
                _resources.SaveDescription(dtoType, description);
                return freshRows;
            }

            /// <summary>
            /// 普通 DTO 直接从归一化文本读取独立数组，避免先建立整张 JToken 树
            /// 再逐行重复创建序列化器。特殊字段仍走原 DTO 转换器；描述已展开
            /// Modifier 引用，不再重复加载引用表。存在全局设置时完整保留原路径。
            /// </summary>
            private Array CreateRows(string description, Type type)
            {
                if (JsonConvert.DefaultSettings != null)
                    return ((MobaLubanBinaryGroupDeserializer)_inner).CreateRows(description, type);
                if (type == typeof(BuffDTO) || type == typeof(ContinuousTagTemplateDTO) || type == typeof(SkillFlowDTO))
                    return JsonNetMobaConfigDtoDeserializer.Instance.DeserializeDtoArray(description, type);
                var rows = (Array)JsonConvert.DeserializeObject(description, type.MakeArrayType());
                if (rows == null) return Array.CreateInstance(type, 0);
                var count = 0;
                foreach (var row in rows) if (row != null) count++;
                if (count == rows.Length) return rows;
                var filtered = Array.CreateInstance(type, count);
                var index = 0;
                foreach (var row in rows) if (row != null) filtered.SetValue(row, index++);
                return filtered;
            }

            public override Array DeserializeFromText(string text, Type dtoType) =>
                Read(dtoType, () => _inner.DeserializeFromText(text, dtoType), () => _inner.DeserializeFromText(text, dtoType));
            public override bool CanHandle(Type dtoType) => _inner.CanHandle(dtoType);
        }
    }
}

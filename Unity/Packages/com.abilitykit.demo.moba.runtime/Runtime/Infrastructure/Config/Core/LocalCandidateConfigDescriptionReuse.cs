using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Config;
using AbilityKit.Demo.Moba.Config.BattleDemo;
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
        private ResourceVersion _version;
        private bool _disposed;
        private bool _loading;

        internal LocalCandidateConfigDescriptionReuse(int entryLimit = MaxEntries, int payloadLimit = MaxPayloadBytes)
        {
            if (entryLimit < 1 || entryLimit > MaxEntries) throw new ArgumentOutOfRangeException(nameof(entryLimit));
            if (payloadLimit < 1 || payloadLimit > MaxPayloadBytes) throw new ArgumentOutOfRangeException(nameof(payloadLimit));
            _entryLimit = entryLimit;
            _payloadLimit = payloadLimit;
        }

        internal int Hits { get; private set; }
        internal int Fallbacks { get; private set; }
        internal long LastVerificationTicks { get; private set; }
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

        private void Load(MobaConfigDatabase database, ITextAssetLoader assets, IMobaConfigLoadProfile original)
        {
            if (_loading)
            {
                original.Load(database);
                return;
            }
            Hits = Fallbacks = 0;
            LastVerificationTicks = 0;
            if (_disposed)
            {
                original.Load(database);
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
                        original.Load(database);
                        return;
                    }
                    LastVerificationTicks = Stopwatch.GetTimestamp() - started;
                    if (!matches) resources = null;
                }
                resources ??= new ResourceVersion(_entryLimit, _payloadLimit);
                resources.BeginRead(assets);
                var groups = MobaLubanConfigGroups.Create(resources, Tables).ToArray();
                var index = Array.FindIndex(groups, group => group.Deserializer is MobaLubanBinaryGroupDeserializer);
                var group = groups[index];
                groups[index] = new ConfigGroup(group.Name, group.Loader,
                    new DescriptionDeserializer((MobaLubanBinaryGroupDeserializer)group.Deserializer, resources, this),
                    group.Tables.ToArray());
                database.LoadFromGroups(groups);
                if (!_disposed && resources.Retainable) _version = resources;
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
            private readonly LubanGroupsMobaConfigLoadProfile _original;

            internal CandidateProfile(LocalCandidateConfigDescriptionReuse owner, ITextAssetLoader assets)
            {
                _owner = owner;
                _assets = assets;
                _original = new LubanGroupsMobaConfigLoadProfile(assets);
            }

            public string Name => _original.Name;
            public void Load(MobaConfigDatabase database) => _owner.Load(database, _assets, _original);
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
            private ITextAssetLoader _source;
            private bool _sealed;
            private readonly Dictionary<string, string> _text = new(StringComparer.Ordinal);
            private readonly Dictionary<string, byte[]> _binary = new(StringComparer.Ordinal);
            internal Dictionary<Type, string> Descriptions { get; } = new();
            internal bool Retainable { get; private set; } = true;

            internal ResourceVersion(int entryLimit, int payloadLimit)
            {
                _entryLimit = entryLimit;
                _payloadLimit = payloadLimit;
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

            private bool ReserveRead(string path, long size)
            {
                if (_sealed) Retainable = false;
                return Reserve(path.Length * 2L + size);
            }

            private bool Reserve(long payload)
            {
                if (!Retainable) return false;
                if (_text.Count + _binary.Count + Descriptions.Count >= _entryLimit || payload > _payloadLimit - _payload)
                {
                    Retainable = false;
                    return false;
                }
                _payload += payload;
                return true;
            }
        }

        private sealed class DescriptionDeserializer : ConfigGroupDeserializerBase
        {
            private readonly MobaLubanBinaryGroupDeserializer _inner;
            private readonly ResourceVersion _resources;
            private readonly LocalCandidateConfigDescriptionReuse _owner;

            internal DescriptionDeserializer(MobaLubanBinaryGroupDeserializer inner, ResourceVersion resources,
                LocalCandidateConfigDescriptionReuse owner)
            {
                _inner = inner;
                _resources = resources;
                _owner = owner;
            }

            public override Array DeserializeFromBytes(byte[] bytes, Type dtoType)
            {
                if (_resources.Retainable && _resources.Descriptions.TryGetValue(dtoType, out var description))
                {
                    try
                    {
                        var rows = _inner.CreateRows(description, dtoType);
                        _owner.Hits++;
                        return rows;
                    }
                    catch (JsonException)
                    {
                        _resources.EvictDescription(dtoType, description);
                        _owner.Fallbacks++;
                        return _inner.DeserializeFromBytes(bytes, dtoType);
                    }
                }
                if (!_resources.Retainable) return _inner.DeserializeFromBytes(bytes, dtoType);
                description = _inner.DescribeTable(bytes, dtoType);
                var freshRows = _inner.CreateRows(description, dtoType);
                _resources.SaveDescription(dtoType, description);
                return freshRows;
            }

            public override Array DeserializeFromText(string text, Type dtoType) => _inner.DeserializeFromText(text, dtoType);
            public override bool CanHandle(Type dtoType) => _inner.CanHandle(dtoType);
        }
    }
}

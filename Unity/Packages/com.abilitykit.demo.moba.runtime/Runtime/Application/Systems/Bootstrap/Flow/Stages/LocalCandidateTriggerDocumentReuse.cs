using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages
{
    /// <summary>
    /// 状态同步候选会话私有的静态文档持有者；每次核对完整来源顺序、目录名单及精确文本。
    /// 目录维持原聚合 DTO 路径，只为独立文件复用文档，不共享任何运行记录或世界依赖。
    /// </summary>
    internal sealed class LocalCandidateTriggerDocumentReuse : IDisposable
    {
        internal const int MaxEntries = 256, MaxPayloadBytes = 8 * 1024 * 1024;
        private readonly int _entryLimit, _payloadLimit;
        private string[] _identity;
        private Dictionary<string, TriggerPlanJsonDatabase.RuntimeDocument> _documents = new();
        private bool _disposed, _loading;

        /// <summary>
        /// 创建有界的显式候选持有者；限制不得超过框架上限。
        /// </summary>
        public LocalCandidateTriggerDocumentReuse(int entryLimit = MaxEntries, int payloadLimit = MaxPayloadBytes)
        {
            if (entryLimit < 1 || entryLimit > MaxEntries) throw new ArgumentOutOfRangeException(nameof(entryLimit));
            if (payloadLimit < 1 || payloadLimit > MaxPayloadBytes) throw new ArgumentOutOfRangeException(nameof(payloadLimit));
            _entryLimit = entryLimit;
            _payloadLimit = payloadLimit;
        }

        /// <summary>
        /// 最近一次装配命中文档的数量。
        /// </summary>
        public int Hits { get; private set; }
        /// <summary>
        /// 是否持有已核验文档版本。
        /// </summary>
        public bool HasRetainedVersion => _identity != null;

        /// <summary>
        /// 装配成功后才保留新文档；失败、来源变化、设置变化或容量越界立即释放旧版本。
        /// 不保留加载器或当前世界的 Cue 工厂。
        /// </summary>
        internal TriggerPlanJsonDatabase Load(IFileSystemTextLoader source, MobaTriggerPlanLoadProfile profile,
            TriggerPlanJsonDatabase.ICueFactory cues)
        {
            Hits = 0;
            if (_disposed || _loading) return MobaTriggerPlanLoader.Load(source, profile, cues);
            _loading = true;
            try
            {
                if (JsonConvert.DefaultSettings != null) { Clear(); return MobaTriggerPlanLoader.Load(source, profile, cues); }
                var identity = new List<string>();
                var frozen = new VerifiedSource();
                long bytes = 0;
                var count = 0;
                foreach (var entry in profile.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Path)) continue;
                    identity.Add(entry.Path); identity.Add(entry.Pattern); identity.Add(entry.IsDirectory.ToString());
                    bytes += (long)((entry.Path?.Length ?? 0) + (entry.Pattern?.Length ?? 0)) * 2;
                    count++;
                    var paths = entry.IsDirectory
                        ? source.GetFiles(entry.Path, string.IsNullOrEmpty(entry.Pattern) ? "**/*.json" : entry.Pattern).ToArray()
                        : new[] { entry.Path };
                    if (entry.IsDirectory) frozen.Directories[(entry.Path, string.IsNullOrEmpty(entry.Pattern) ? "**/*.json" : entry.Pattern)] = paths;
                    foreach (var path in paths)
                    {
                        count++;
                        identity.Add(path);
                        var found = source.TryLoad(path, out var text);
                        frozen.Texts[path] = found ? text : null;
                        identity.Add(found ? text : null);
                        identity.Add(found.ToString());
                        bytes += (long)(path?.Length ?? 0) * 2 + (long)(text?.Length ?? 0) * 2;
                        if (count > _entryLimit || bytes > _payloadLimit || text?.Length > 2 * 1024 * 1024)
                        {
                            Clear();
                            return MobaTriggerPlanLoader.Load(source, profile, cues);
                        }
                    }
                }
                var eligible = JsonConvert.DefaultSettings == null && count <= _entryLimit && bytes <= _payloadLimit;
                var same = eligible && _identity != null && _identity.SequenceEqual(identity, StringComparer.Ordinal);
                var previous = same ? _documents : new Dictionary<string, TriggerPlanJsonDatabase.RuntimeDocument>();
                var retainedIdentity = same ? _identity : identity.ToArray();
                Clear();
                if (!eligible) return MobaTriggerPlanLoader.Load(source, profile, cues);
                var next = new Dictionary<string, TriggerPlanJsonDatabase.RuntimeDocument>();
                var ordinal = 0;
                var database = MobaTriggerPlanLoader.LoadCandidate(frozen, profile, cues, (db, path) =>
                {
                    var key = (ordinal++).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + path;
                    previous.TryGetValue(key, out var document);
                    db.Load(frozen, path, document, out var validated);
                    if (validated != null) next.Add(key, validated);
                    if (document != null && ReferenceEquals(document, validated)) Hits++;
                });
                if (JsonConvert.DefaultSettings == null)
                {
                    _identity = retainedIdentity;
                    _documents = next;
                }
                return database;
            }
            catch { Clear(); throw; }
            finally { _loading = false; }
        }

        private void Clear()
        {
            _identity = null;
            _documents = new Dictionary<string, TriggerPlanJsonDatabase.RuntimeDocument>();
        }

        /// <summary>
        /// 单次装配读取本次已核对的文本和目录；离开装配即释放，不作为跨世界资源服务。
        /// </summary>
        private sealed class VerifiedSource : IFileSystemTextLoader
        {
            internal readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal);
            internal readonly Dictionary<(string, string), string[]> Directories = new();
            public bool TryLoad(string id, out string text) => Texts.TryGetValue(id, out text) && text != null;
            public IEnumerable<string> GetFiles(string directory, string pattern) =>
                Directories.TryGetValue((directory, pattern), out var paths) ? paths : Array.Empty<string>();
        }

        /// <summary>
        /// 会话结束释放全部静态文档；后续误用仅走默认路径。
        /// </summary>
        public void Dispose() { _disposed = true; Clear(); }
    }
}

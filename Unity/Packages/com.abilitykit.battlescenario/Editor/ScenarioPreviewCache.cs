using System;
using System.Collections.Generic;
using System.IO;
using AbilityKit.Scenario;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 在编辑器内缓存已保存用例的预览结果，按最近访问顺序淘汰超量条目。
    /// </summary>
    public sealed class ScenarioPreviewCache<TPreview>
    {
        private readonly int _capacity;
        private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(
            Path.DirectorySeparatorChar == '/' ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<Entry> _recency = new();

        private readonly struct Entry
        {
            internal readonly string Path;
            internal readonly string Source;
            internal readonly string ScenePath;
            internal readonly string SceneSource;
            internal readonly TPreview Preview;

            internal Entry(string path, string source, string scenePath, string sceneSource, TPreview preview)
            {
                Path = path;
                Source = source;
                ScenePath = scenePath;
                SceneSource = sceneSource;
                Preview = preview;
            }
        }

        /// <summary>
        /// 创建窗口生命周期内使用的内存缓存；容量必须大于零。
        /// </summary>
        public ScenarioPreviewCache(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
        }

        /// <summary>
        /// 当前保留的结果数量。
        /// </summary>
        public int Count => _entries.Count;

        /// <summary>
        /// 检查是否保留结果，不读取文件或改变访问顺序。
        /// </summary>
        public bool Contains(string path) => _entries.ContainsKey(Path.GetFullPath(path));

        /// <summary>
        /// 清空结果；项目配置或表现资源变化时，由调用方主动清空。
        /// </summary>
        public void Clear()
        {
            _entries.Clear();
            _recency.Clear();
        }

        /// <summary>
        /// 比较用例与关联场景的文本。命中时不编译；未命中时以编译结果创建预览。
        /// 读取、编译或创建失败时移除该用例的旧结果，并将失败交给调用方。
        /// </summary>
        public TPreview GetOrCreate(string path, Func<TestScenario, TPreview> create)
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            return GetOrCreate(path, (_, scenario) => create(scenario));
        }

        /// <summary>
        /// 创建预览时同时提供原始用例元数据，供宿主选择预览方式；不改变编译结果。
        /// </summary>
        public TPreview GetOrCreate(string path, Func<BattleScenarioDocument, TestScenario, TPreview> create)
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            var fullPath = Path.GetFullPath(path);
            _entries.TryGetValue(fullPath, out var cached);
            try
            {
                var source = File.ReadAllText(fullPath);
                var sameCase = cached != null && cached.Value.Source == source;
                string sceneSource = null;
                if (sameCase)
                {
                    var entry = cached.Value;
                    if (entry.ScenePath != null) sceneSource = File.ReadAllText(entry.ScenePath);
                    if (entry.SceneSource == sceneSource)
                    {
                        _recency.Remove(cached);
                        _recency.AddLast(cached);
                        return entry.Preview;
                    }
                }

                var document = BattleScenarioCodec.Parse(source);
                var scenePath = string.IsNullOrWhiteSpace(document.ScenarioRef) ? null :
                    BattleScenarioCodec.ResolveScenePath(fullPath, document.ScenarioRef);
                var scenario = BattleScenarioCompiler.Compile(document, _ =>
                {
                    sceneSource ??= File.ReadAllText(scenePath);
                    return BattleScenarioCodec.ParseScene(sceneSource);
                });
                var preview = create(document, scenario);
                if (cached != null) Remove(cached);
                _entries.Add(fullPath, _recency.AddLast(new Entry(fullPath, source, scenePath, sceneSource, preview)));
                if (_entries.Count > _capacity) Remove(_recency.First);
                return preview;
            }
            catch
            {
                if (_entries.TryGetValue(fullPath, out var stale)) Remove(stale);
                throw;
            }
        }

        private void Remove(LinkedListNode<Entry> node)
        {
            _entries.Remove(node.Value.Path);
            _recency.Remove(node);
        }
    }
}

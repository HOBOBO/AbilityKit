using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime.Config.Plans;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace AbilityKit.Triggering.Runtime.Plan.Json
{
    /// <summary>
    /// 保留现有 JSON 加载入口，将解析转换和计划存储委托给独立组件。
    /// </summary>
    public sealed partial class TriggerPlanJsonDatabase
    {
        /// <summary>
        /// Cue 工厂接口。
        /// 负责将 JSON 中的通用 Cue 描述解析为具体的 ITriggerCue 实例。
        /// </summary>
        public interface ICueFactory
        {
            /// <summary>
            /// 按表现描述构造宿主 Cue，不参与动作绑定或执行顺序。
            /// </summary>
            ITriggerCue Create(in TriggerCueDescriptor descriptor);
        }

        /// <summary>
        /// 默认 Cue 工厂：始终返回 NullTriggerCue
        /// 业务项目可注册自定义实现
        /// </summary>
        public sealed class DefaultCueFactory : ICueFactory
        {
            /// <summary>
            /// 复用的默认表现工厂。
            /// </summary>
            public static readonly DefaultCueFactory Instance = new DefaultCueFactory();

            private DefaultCueFactory() { }

            /// <summary>
            /// 为解释表现描述提供默认实现，不自动装配宿主资源服务。
            /// </summary>
            public ITriggerCue Create(in TriggerCueDescriptor descriptor)
            {
                return NullTriggerCue.Instance;
            }
        }

        /// <summary>
        /// 由宿主从逻辑资源标识提供 JSON 文本，不限定文件或其他存储实现。
        /// </summary>
        public interface ITextLoader
        {
            /// <summary>
            /// 以资源标识查找文本；无法读取时返回 false。
            /// </summary>
            bool TryLoad(string id, out string text);
        }

        /// <summary>
        /// 为一个稳定发布入口保留最后一次成功加载的运行时 JSON 文本及其内容版本。
        /// </summary>
        /// <remarks>
        /// 仅复用摘要，不持有解析结果、运行时记录或 Cue。按精确文本比较，最多保留一份
        /// 不超过 2097152 个 UTF-16 代码单元的文本；丢弃此缓存实例即可释放该引用。
        /// </remarks>
        public sealed class RuntimeContentRevisionCache
        {
            internal const int MaxSourceLength = 2 * 1024 * 1024;
            private volatile Entry _last;

            internal string Find(string source)
            {
                var entry = _last;
                return entry != null && string.Equals(source, entry.Source, StringComparison.Ordinal)
                    ? entry.Revision
                    : null;
            }

            internal void Remember(string source, string revision)
            {
                _last = new Entry(source, revision);
            }

            /// <summary>
            /// 保存文本及对应内容版本，供同一文档后续装配复用哈希结果。
            /// </summary>
            private sealed class Entry
            {
                internal readonly string Source;
                internal readonly string Revision;

                internal Entry(string source, string revision)
                {
                    Source = source;
                    Revision = revision;
                }
            }
        }

        /// <summary>
        /// 成功装配后验证的静态运行时文档；保存精确源文本、修订及有界私有解析值模板。
        /// 每次使用独立装配运行记录、执行根和 Cue，不持有世界或可变运行数据。
        /// </summary>
        public sealed class RuntimeDocument
        {
            private readonly string _source;
            private readonly RuntimeParsedTemplate _template;

            /// <summary>
            /// 私有解析模板的逻辑载荷预算，不包含已由调用方计费的源文本；不是托管堆实际占用测量。
            /// 超限时为零，文档仍可沿文本路径重新解析。
            /// </summary>
            public long ParsedValueBytes => _template?.PayloadBytes ?? 0;

            /// <summary>
            /// 原解析算法确认的文档格式。
            /// </summary>
            public TriggerPlanJsonFormat Format { get; }

            /// <summary>
            /// 原内容版本算法生成的修订值。
            /// </summary>
            public string ContentRevision { get; }

            internal RuntimeDocument(string source, string revision, RuntimeParsedTemplate template)
            {
                _source = source;
                _template = template;
                ContentRevision = revision;
                Format = TriggerPlanJsonFormat.Runtime;
            }

            /// <summary>
            /// 按精确文本核对来源；全局 JSON 设置存在时不得复用验证结论。
            /// </summary>
            public bool Matches(string source) => JsonConvert.DefaultSettings == null &&
                string.Equals(_source, source, StringComparison.Ordinal);

            internal TriggerPlanRecordStore<Record> Read(Func<TriggerCueDescriptor, ITriggerCue> createCue,
                DocumentLoadMeasurement timing, bool firstMerge) => _template?.Read(createCue, timing, firstMerge);
        }

        /// <summary>
        /// 最近一次显式文档装配的阶段时间，单位为 Stopwatch tick；默认加载入口不测量。
        /// 解码、模板捕获或复制、模块展开、转换绑定互不重叠，不含合并或整个世界初始化。
        /// </summary>
        public (long Decode, long Copy, long Expand, long Convert, bool TemplateHit)? LastDocumentLoadTiming { get; private set; }

        /// <summary>
        /// 暂存一次显式文档加载的各阶段耗时和解析模板命中标记；耗时用秒表计数，不包含数据库发布。
        /// </summary>
        internal sealed class DocumentLoadMeasurement
        {
            internal long Decode, Copy, Expand, Convert;
            internal bool MeasureRecords { get; set; }
            internal long CueFactory, FlatPlan, ExecutionRoot, Append;
            internal int Records;
            internal bool TemplateHit;
        }

        /// <summary>
        /// 一个生效或历史配置行的事件、扁平计划、范围与执行根；绑定时必须从同一记录取值。
        /// </summary>
        public readonly struct Record
        {
            /// <summary>
            /// 这条配置行用于按规则检索的标识。
            /// </summary>
            public readonly int TriggerId;
            /// <summary>
            /// 该行保留的事件名称。
            /// </summary>
            public readonly string EventName;
            /// <summary>
            /// 将该行绑定到事件总线时使用的数字标识。
            /// </summary>
            public readonly int EventId;
            /// <summary>
            /// 决定按全局还是所有者范围装配该行。
            /// </summary>
            public readonly TriggerPlanScope Scope;
            /// <summary>
            /// 该行的扁平计划描述；有执行根时不能当作同一条规则的回退执行路径。
            /// </summary>
            public readonly TriggerPlan<object> Plan;
            /// <summary>
            /// 可选的执行树根；为空时宿主可走扁平计划路径。
            /// </summary>
            public readonly ITriggerPlanExecutable ExecutionRoot;

            /// <summary>
            /// 从同一行构造事件与执行描述，不进行订阅注册。
            /// </summary>
            public Record(int triggerId, string eventName, int eventId, TriggerPlanScope scope, in TriggerPlan<object> plan, ITriggerPlanExecutable executionRoot = null)
            {
                TriggerId = triggerId;
                EventName = eventName;
                EventId = eventId;
                Scope = scope;
                Plan = plan;
                ExecutionRoot = executionRoot;
            }
        }

        private TriggerPlanRecordStore<Record> _store = new(record => (record.TriggerId, record.ExecutionRoot));
        private ICueFactory _cueFactory = DefaultCueFactory.Instance;

        /// <summary>
        /// 表示已加载的计划、字符串和黑板声明的内容修订；运行时注入的记录没有可验证的数据来源时为 null。
        /// </summary>
        public string ContentRevision { get; private set; } = EmptyRevision;

        private const string EmptyRevision = "trigger-plan:empty:1";

        /// <summary>
        /// 表示当前数据库实例的修改代次，用于发现绑定以后发生的替换；不是内容标识。
        /// </summary>
        public long MutationVersion { get; private set; }

#if UNITY_EDITOR
        /// <summary>
        /// 在宿主已验证订阅、黑板和执行生命周期兼容后，替换发布内容；不初始化或释放局内状态。
        /// 候选库在切换后不应再被修改。
        /// </summary>
        public void AdoptValidatedPublishedContent(TriggerPlanJsonDatabase candidate)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            _store = candidate._store;
            ContentRevision = candidate.ContentRevision;
            MutationVersion++;
        }
#endif

        /// <summary>
        /// 直接加载后按输入顺序返回原始行，可能含重复 ID。
        /// 合库或成功按 ID 写入后，每个 ID 只保留生效记录，位置按 ID 首次出现的顺序排列。
        /// </summary>
        public IReadOnlyList<Record> Records => _store.Records;

        /// <summary>
        /// 返回已加载但尚未由此入口应用到宿主的黑板初始化配置。
        /// </summary>
        public IReadOnlyList<BlackboardInitializationPlan> Blackboards => _store.Blackboards;

        /// <summary>
        /// 获取或设置加载时使用的 Cue 工厂；赋空值恢复默认工厂。
        /// </summary>
        public ICueFactory CueFactory
        {
            get => _cueFactory ?? DefaultCueFactory.Instance;
            set => _cueFactory = value ?? DefaultCueFactory.Instance;
        }

        /// <summary>
        /// 查询非零 ID 对应的字符串。
        /// </summary>
        public bool TryGetString(int id, out string value) => _store.TryGetString(id, out value!);

        /// <summary>
        /// 按 ID 查询完整记录；直接加载的输入有重复 ID 时，返回最后加载的一条记录。
        /// </summary>
        /// <remarks>
        /// 运行态应从这条记录同时读取作用域、计划和执行根。执行根为空时，不回退到同 ID 的旧执行根。
        /// </remarks>
        public bool TryGetRecordByTriggerId(int triggerId, out Record record) => _store.TryGetRecord(triggerId, out record);

        /// <summary>
        /// 按 ID 查询索引记录对应的计划；需要作用域或执行根时，应查询完整记录。
        /// </summary>
        public bool TryGetPlanByTriggerId(int triggerId, out TriggerPlan<object> plan)
        {
            if (TryGetRecordByTriggerId(triggerId, out var record))
            {
                plan = record.Plan;
                return true;
            }

            plan = default;
            return false;
        }

        /// <summary>
        /// 查询历史执行根索引；原始输入重复时索引保留最后一个非空执行根。
        /// </summary>
        /// <remarks>
        /// 直接加载重复 ID 时，返回的执行根可能不是索引记录上的执行根，不要用本方法为计划配对。
        /// 合库或成功按 ID 写入后，索引只对应生效记录；无执行根时不再保留历史值。
        /// </remarks>
        public bool TryGetExecutionRootByTriggerId(int triggerId, out ITriggerPlanExecutable root) =>
            _store.TryGetRoot(triggerId, out root!);

        /// <summary>
        /// 写入非零 ID 的字符串，按参数决定是否覆盖已有值。
        /// </summary>
        public void AddString(int id, string value, bool replaceExisting = true)
        {
            _store.AddString(id, value, replaceExisting);
            ContentRevision = ContentRevision == null ? null : HashRevision(new JArray(ContentRevision, id, value, replaceExisting));
            MutationVersion++;
        }

        /// <summary>
        /// 按 ID 写入整条记录；成功写入时先收敛目标库中的重复 ID，并同步执行根索引。
        /// </summary>
        public void AddRecord(in Record record, bool replaceExisting = true)
        {
            _store.AddRecord(in record, replaceExisting);
            ContentRevision = null;
            MutationVersion++;
        }

        /// <summary>
        /// 合并字符串、触发器计划和黑板初始化配置；计划按 ID 首次出现的顺序合并生效记录。
        /// </summary>
        /// <param name="source">待合并的源库，不会被修改；为空或为当前库时不执行合并。</param>
        /// <param name="replaceExisting">是否用源库的生效记录覆盖目标库已有的同 ID 记录，不改变单库内最后一条生效的规则。</param>
        /// <remarks>
        /// 此操作不发现文件、不校验配置，也不初始化黑板；由宿主决定输入、合并顺序及校验时机。
        /// </remarks>
        public void MergeFrom(TriggerPlanJsonDatabase source, bool replaceExisting = true)
        {
            if (source == null || ReferenceEquals(source, this)) return;
            _store.MergeFrom(source._store, replaceExisting);
            ContentRevision = MergeRevision(ContentRevision, source.ContentRevision, replaceExisting);
            MutationVersion++;
        }

        private static string MergeRevision(string target, string source, bool replaceExisting) =>
            target == null || source == null ? null : HashRevision(new JArray(target, source, replaceExisting));

        /// <summary>
        /// 将已加载的全局黑板初始化配置应用到可写解析器。
        /// </summary>
        public void InitializeBlackboards(IBlackboardResolver resolver, bool replaceExisting = true)
        {
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            if (!(resolver is IMutableBlackboardResolver mutable))
            {
                throw new InvalidOperationException(
                    $"Blackboard resolver must implement {nameof(IMutableBlackboardResolver)} to apply Runtime Plan initialization.");
            }

            BlackboardInitialization.Apply(
                _store.Blackboards,
                mutable,
                BlackboardInitializationScopes.Global,
                replaceExisting);
        }

        /// <summary>
        /// 将已加载的初始化配置交给宿主的所有者黑板存储。
        /// </summary>
        public void ConfigureOwnerBlackboards(IOwnerBlackboardStore store, bool releaseExisting = true)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            store.Configure(_store.Blackboards, releaseExisting);
        }

        /// <summary>
        /// 从指定加载器读取必需的 JSON 文本，并替换当前计划数据。
        /// </summary>
        public void Load(ITextLoader loader, string id) => Load(loader, id, null);

        /// <summary>
        /// 读取当前 JSON 并重新装配记录；可选地复用默认设置下相同运行时文档的内容版本。
        /// 自定义 JSON 设置、源文档及超限文档仍完整计算版本。
        /// </summary>
        public void Load(ITextLoader loader, string id, RuntimeContentRevisionCache revisionCache)
        {
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            if (string.IsNullOrEmpty(id)) throw new ArgumentException(nameof(id));

            if (!loader.TryLoad(id, out var json) || string.IsNullOrEmpty(json))
            {
                throw new InvalidOperationException($"Trigger plan json not found or empty: {id}");
            }

            LoadFromJson(json, id, revisionCache);
        }

        /// <summary>
        /// 读取 JSON 并替换记录与索引；解析或转换失败不替换已有存储。
        /// </summary>
        public void LoadFromJson(string json, string sourceName = null) => LoadFromJson(json, sourceName, null);

        /// <summary>
        /// 重新读取必需资源，可选复用已验证静态文档；仅成功装配后返回可保留的新文档。
        /// </summary>
        public void Load(ITextLoader loader, string id, RuntimeDocument document, out RuntimeDocument validatedDocument)
            => LoadDocument(loader, id, document, out validatedDocument, false);

        /// <summary>
        /// 替换为从空库覆盖合入首个文件的结果，保留首次出现顺序及最后一条完整记录。
        /// 返回的静态文档仍对应单文件版本，不含合并修订；失败不替换旧库。
        /// </summary>
        public void LoadFirstMergedDocument(ITextLoader loader, string id, RuntimeDocument document, out RuntimeDocument validatedDocument)
            => LoadDocument(loader, id, document, out validatedDocument, true);

        private void LoadDocument(ITextLoader loader, string id, RuntimeDocument document, out RuntimeDocument validatedDocument, bool firstMerge)
        {
            validatedDocument = null;
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            if (string.IsNullOrEmpty(id)) throw new ArgumentException(nameof(id));
            if (!loader.TryLoad(id, out var json) || string.IsNullOrEmpty(json))
                throw new InvalidOperationException($"Trigger plan json not found or empty: {id}");
            LoadDocumentJson(json, id, document, out validatedDocument, firstMerge);
        }

        /// <summary>
        /// 相同默认设置的 Runtime 文档复制独立解析值；无法保留模板时仍解码新 DTO。
        /// 转换失败不发布数据库，也不返回新的已验证文档。单文档最多保留 2Mi UTF-16 代码单元。
        /// </summary>
        public void LoadFromJson(string json, string sourceName, RuntimeDocument document, out RuntimeDocument validatedDocument)
            => LoadDocumentJson(json, sourceName, document, out validatedDocument, false);

        private void LoadDocumentJson(string json, string sourceName, RuntimeDocument document, out RuntimeDocument validatedDocument, bool firstMerge)
        {
            validatedDocument = null;
            var timing = new DocumentLoadMeasurement();
            try
            {
                var eligible = json != null && json.Length <= RuntimeContentRevisionCache.MaxSourceLength &&
                    JsonConvert.DefaultSettings == null;
                TriggerPlanRecordStore<Record> store;
                string revision;
                TriggerPlanJsonFormat format;
                RuntimeParsedTemplate template = null;
                if (eligible && document != null && document.Matches(json))
                {
                    store = document.Read(CreateCue, timing, firstMerge);
                    if (store == null)
                    {
                        TriggerPlanDatabaseDto dto;
                        var started = System.Diagnostics.Stopwatch.GetTimestamp();
                        try { dto = JsonConvert.DeserializeObject<TriggerPlanDatabaseDto>(json); }
                        finally { timing.Decode = System.Diagnostics.Stopwatch.GetTimestamp() - started; }
                        store = TriggerPlanJsonReader.Read(dto, CreateCue, timing);
                    }
                    revision = document.ContentRevision;
                    format = document.Format;
                }
                else
                {
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    TriggerPlanDatabaseDto dto;
                    try { dto = TriggerPlanJsonReader.Parse(json, sourceName, out format); }
                    finally { timing.Decode = System.Diagnostics.Stopwatch.GetTimestamp() - started; }
                    if (eligible && format == TriggerPlanJsonFormat.Runtime)
                    {
                        started = System.Diagnostics.Stopwatch.GetTimestamp();
                        try { template = RuntimeParsedTemplate.Capture(dto, RuntimeParsedTemplate.MaxBytes - json.Length * 2L); }
                        finally { timing.Copy = System.Diagnostics.Stopwatch.GetTimestamp() - started; }
                    }
                    store = TriggerPlanJsonReader.Read(dto, CreateCue, timing);
                    revision = ComputeRevision(dto);
                }

                if (firstMerge) store.NormalizeForFirstMerge();
                Publish(store, firstMerge ? MergeRevision(EmptyRevision, revision, true) : revision);
                if (eligible && format == TriggerPlanJsonFormat.Runtime && JsonConvert.DefaultSettings == null)
                    validatedDocument = document != null && document.Matches(json)
                        ? document : new RuntimeDocument(json, revision, template);
            }
            finally
            {
                LastDocumentLoadTiming = (timing.Decode, timing.Copy, timing.Expand, timing.Convert, timing.TemplateHit);
            }
        }

        private void LoadFromJson(string json, string sourceName, RuntimeContentRevisionCache revisionCache)
        {
            var isCacheCandidate = revisionCache != null && json != null &&
                json.Length <= RuntimeContentRevisionCache.MaxSourceLength && JsonConvert.DefaultSettings == null;
            /*
             * 缓存只跳过相同文档的内容版本计算；即使命中，也要重新读取记录并装配本次的 Cue。
             */
            var store = TriggerPlanJsonReader.Read(json, sourceName, CreateCue, out var dto, out var format);
            var canReuse = isCacheCandidate && format == TriggerPlanJsonFormat.Runtime && JsonConvert.DefaultSettings == null;
            var cached = canReuse ? revisionCache.Find(json) : null;
            string revision;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("trigger.revision"))
#endif
                revision = cached ?? ComputeRevision(dto);
            /*
             * 读取、转换或计算内容版本失败时，不把候选存储暴露为当前生效内容。
             */
            Publish(store, revision);
            if (canReuse && cached == null)
            {
                revisionCache.Remember(json, revision);
            }
        }

        internal void LoadFromDto(TriggerPlanDatabaseDto dto) =>
            Publish(TriggerPlanJsonReader.Read(dto, CreateCue), ComputeRevision(dto));

        private static string ComputeRevision(TriggerPlanDatabaseDto dto)
        {
            string canonical;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("trigger.revisionSerialize"))
#endif
                canonical = SerializeRevision(dto);
            return HashCanonicalRevision(canonical);
        }

        private static readonly RevisionContractResolver RevisionContracts = new RevisionContractResolver();

        private static string SerializeRevision(TriggerPlanDatabaseDto dto)
        {
            using var buffer = new StringWriter(CultureInfo.InvariantCulture);
            using var writer = new JsonTextWriter(buffer) { Formatting = Formatting.None };
            new JsonSerializer { ContractResolver = RevisionContracts }.Serialize(writer, dto);
            return buffer.ToString();
        }

        /// <summary>
        /// 只为版本计算缓存按最终 JSON 名称排序的对象契约，保留数组及动作顺序。
        /// </summary>
        private sealed class RevisionContractResolver : DefaultContractResolver
        {
            protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization serialization)
                => base.CreateProperties(type, serialization)
                    .OrderBy(property => property.PropertyName, StringComparer.Ordinal).ToList();

            protected override JsonDictionaryContract CreateDictionaryContract(Type type)
            {
                var contract = base.CreateDictionaryContract(type);
                contract.Converter = new RevisionDictionaryWriter();
                return contract;
            }
        }

        /// <summary>
        /// 版本 DTO 的字典键为字符串或整数，整数先转成属性名再排序，例如 10 在 2 前。
        /// </summary>
        private sealed class RevisionDictionaryWriter : JsonConverter
        {
            /// <summary>
            /// 仅用于非泛型字典接口可枚举的 DTO 字典。
            /// </summary>
            public override bool CanConvert(Type type) => typeof(System.Collections.IDictionary).IsAssignableFrom(type);

            /// <summary>
            /// 按序写出键值，不改变输入字典或嵌套对象。
            /// </summary>
            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                var dictionary = (System.Collections.IDictionary)value;
                var entries = new KeyValuePair<string, object>[dictionary.Count];
                var index = 0;
                foreach (System.Collections.DictionaryEntry entry in dictionary)
                    entries[index++] = new KeyValuePair<string, object>(
                        Convert.ToString(entry.Key, CultureInfo.InvariantCulture), entry.Value);
                Array.Sort(entries, (left, right) => string.CompareOrdinal(left.Key, right.Key));
                writer.WriteStartObject();
                foreach (var entry in entries)
                {
                    writer.WritePropertyName(entry.Key);
                    serializer.Serialize(writer, entry.Value);
                }
                writer.WriteEndObject();
            }

            /// <summary>
            /// 版本写入器不参与反序列化。
            /// </summary>
            public override bool CanRead => false;

            /// <summary>
            /// 不支持使用版本写入器读取配置。
            /// </summary>
            public override object ReadJson(JsonReader reader, Type type, object existingValue, JsonSerializer serializer)
                => throw new NotSupportedException();
        }

        private void Publish(TriggerPlanRecordStore<Record> store, string revision)
        {
            _store = store;
            ContentRevision = revision;
            MutationVersion++;
        }

        private static string HashRevision(JToken value)
        {
            string canonical;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("trigger.revisionRender"))
#endif
                canonical = RenderCanonicalRevision(value);
            return HashCanonicalRevision(canonical);
        }

        private static string HashCanonicalRevision(string canonical)
        {
            using var hash = SHA256.Create();
            byte[] bytes;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("trigger.revisionUtf8"))
#endif
                bytes = Encoding.UTF8.GetBytes(canonical);
#if NET10_0_OR_GREATER
            using var digestStage = AbilityKit.Diagnostics.ThreadStage.Begin("trigger.revisionDigest");
#endif
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        internal static string RenderCanonicalRevision(JToken value)
        {
            using var buffer = new StringWriter(CultureInfo.InvariantCulture);
            using var writer = new JsonTextWriter(buffer) { Formatting = Formatting.None };
            WriteCanonicalRevision(writer, value);
            return buffer.ToString();
        }

        private static void WriteCanonicalRevision(JsonWriter writer, JToken value)
        {
            if (value is JObject obj)
            {
                writer.WriteStartObject();
                /*
                 * 规范化对象属性顺序消除属性排列造成的差异；数组保持输入顺序，
                 * 因为触发器记录与动作在数组中的顺序具有运行含义。
                 */
                var properties = new JProperty[obj.Count];
                var index = 0;
                for (var child = obj.First; child != null; child = child.Next)
                    properties[index++] = (JProperty)child;
                Array.Sort(properties, ComparePropertyNames);
                foreach (var property in properties)
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalRevision(writer, property.Value);
                }

                writer.WriteEndObject();
            }
            else if (value is JArray array)
            {
                writer.WriteStartArray();
                for (var item = array.First; item != null; item = item.Next)
                    WriteCanonicalRevision(writer, item);
                writer.WriteEndArray();
            }
            else
            {
                value.WriteTo(writer);
            }
        }

        private static readonly Comparison<JProperty> ComparePropertyNames =
            (left, right) => string.CompareOrdinal(left.Name, right.Name);

        private ITriggerCue CreateCue(TriggerCueDescriptor descriptor) => CueFactory.Create(in descriptor);
    }
}

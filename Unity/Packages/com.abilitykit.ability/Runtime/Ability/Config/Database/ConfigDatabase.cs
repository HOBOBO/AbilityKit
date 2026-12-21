using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// DTO 表接口，用于存储原始 DTO 对象
    /// </summary>
    public interface IDtoTable<TDto> where TDto : class
    {
        /// <summary>
        /// 表中当前已索引的 DTO 数量。
        /// </summary>
        int Count { get; }
        /// <summary>
        /// 按整数标识取得 DTO；不存在时抛出键未找到异常。
        /// </summary>
        TDto Get(int id);
        /// <summary>
        /// 按整数标识尝试取得 DTO；不存在时返回假，输出空引用。
        /// </summary>
        bool TryGet(int id, out TDto dto);
        /// <summary>
        /// 枚举当前表中的 DTO；内置表返回实时视图，不保证排序。
        /// </summary>
        IEnumerable<TDto> All();
    }

    /// <summary>
    /// 通用配置数据库实现
    /// </summary>
    public partial class ConfigDatabase : IConfigDatabase
    {
        private const string DefaultKey = "config";

        private readonly IConfigTableRegistry _registry;
        private readonly IConfigDeserializer _deserializer;
        /*
         * 使用完整类型名匹配，避免加载路径依赖运行时 Type 实例的身份判断。
         */
        private readonly Dictionary<Type, object> _tables = new Dictionary<Type, object>(TypeNameComparer.Instance);
        private readonly Dictionary<Type, object> _dtoTables = new Dictionary<Type, object>(TypeNameComparer.Instance);
        private long _version;

        /// <summary>
        /// 已提交版本，初始为零；成功全量提交或非空增量批次提交后递增。
        /// </summary>
        public long Version => _version;

        /// <summary>
        /// 绑定非空的表注册器和反序列化器；此时不读取数据或加载配置。
        /// </summary>
        public ConfigDatabase(IConfigTableRegistry registry, IConfigDeserializer deserializer)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _deserializer = deserializer ?? throw new ArgumentNullException(nameof(deserializer));
        }

        /// <summary>
        /// 取得已缓存且类型匹配的运行时表；尚无匹配表时创建并缓存空表。
        /// </summary>
        /// <remarks>存在表对象不代表存在已加载的数据。全量重载后需重新查询表引用。</remarks>
        public IConfigTable<TEntry> GetTable<TEntry>() where TEntry : class
        {
            if (_tables.TryGetValue(typeof(TEntry), out var obj) && obj is IConfigTable<TEntry> table)
            {
                return table;
            }

            table = CreateTable<TEntry>();
            _tables[typeof(TEntry)] = table;
            return table;
        }

        /// <summary>
        /// 尝试返回已缓存且类型匹配的运行时表；未命中时返回假，不创建空表。
        /// </summary>
        public bool TryGetTable<TEntry>(out IConfigTable<TEntry> table) where TEntry : class
        {
            if (_tables.TryGetValue(typeof(TEntry), out var obj) && obj is IConfigTable<TEntry> t)
            {
                table = t;
                return true;
            }
            table = null;
            return false;
        }

        private IntKeyConfigTable<TEntry> CreateTable<TEntry>() where TEntry : class
        {
            return new IntKeyConfigTable<TEntry>();
        }

        #region DtoTable Support

        /// <summary>
        /// 取得类型匹配的 DTO 表；尚无匹配表时创建并缓存空表。
        /// </summary>
        public IDtoTable<TDto> GetDtoTable<TDto>() where TDto : class
        {
            if (_dtoTables.TryGetValue(typeof(TDto), out var obj) && obj is IDtoTable<TDto> table)
            {
                return table;
            }

            table = new DtoTable<TDto>();
            _dtoTables[typeof(TDto)] = table;
            return table;
        }

        /// <summary>
        /// 按键取得 DTO；缺少表时先建空表，缺少条目时抛出键未找到异常。
        /// </summary>
        public TDto GetDto<TDto>(int id) where TDto : class
        {
            return GetDtoTable<TDto>().Get(id);
        }

        /// <summary>
        /// 尝试按键取得 DTO；缺少表时仍会创建空表，未命中时返回假。
        /// </summary>
        public bool TryGetDto<TDto>(int id, out TDto dto) where TDto : class
        {
            return GetDtoTable<TDto>().TryGet(id, out dto);
        }

        #endregion

        #region Private Helpers

        #endregion

        #region Incremental Loading

        /// <summary>
        /// 增量配置变更记录
        /// </summary>
        public class IncrementalChange
        {
            /// <summary>
            /// 与注册表对应的表路径键，不拼接基础目录。
            /// </summary>
            public string TableName { get; }
            /// <summary>
            /// 二进制整表输入；文本变更中为空，数组不复制。
            /// </summary>
            public byte[] Bytes { get; }
            /// <summary>
            /// 文本整表输入；二进制变更中为空。
            /// </summary>
            public string Text { get; }
            /// <summary>
            /// 表级删除标记；已加载表不支持增量删除，应由全量重载替换表集。
            /// </summary>
            public bool IsDeleted { get; }

            /// <summary>
            /// 记录字节形式的整表变更；空引用或长度为零表示请求删除表。
            /// </summary>
            public IncrementalChange(string tableName, byte[] bytes)
            {
                TableName = tableName;
                Bytes = bytes;
                Text = null;
                IsDeleted = bytes == null || bytes.Length == 0;
            }

            /// <summary>
            /// 记录文本形式的整表变更；空引用或空字符串表示请求删除表。
            /// </summary>
            public IncrementalChange(string tableName, string text)
            {
                TableName = tableName;
                Bytes = null;
                Text = text;
                IsDeleted = string.IsNullOrEmpty(text);
            }
        }

        /// <summary>
        /// 重建指定表的内容并发布结果；增量按整表输入替换，而不是逐条合并。
        /// </summary>
        public ConfigReloadResult ReloadIncremental(IReadOnlyList<IncrementalChange> changes) =>
            ReloadIncremental(changes, publishResult: true);

        /// <summary>
        /// 先构建各目标表并校验替换能力，再提交增量批次。
        /// </summary>
        /// <param name="changes">整表变更列表；空批次直接返回成功，不推进版本也不通知。</param>
        /// <param name="publishResult">是否在该入口发布结果；跨源协调方可关闭通知并自行发布联合结果。</param>
        /// <returns>配置重载结果；成功时的条目标识来自本次输入，不是逐条差异。</returns>
        /// <remarks>
        /// 已有 DTO 表和运行时表均存在时原位替换，并要求自定义表实现内容替换契约且类型不变。
        /// 提交前的准备失败不会更新表或版本；自定义表在提交中抛出异常时不提供跨表回滚。
        /// </remarks>
        public ConfigReloadResult ReloadIncremental(IReadOnlyList<IncrementalChange> changes, bool publishResult)
        {
            if (changes == null || changes.Count == 0)
            {
                return ConfigReloadResult.Success(DefaultKey, _version, fullReload: false, changedIds: null);
            }

            var allChangedIds = new HashSet<int>();
            var tables = _registry.Tables;
            var preparedUpdates = new List<PreparedIncrementalTableUpdate>();
            var preparedByEntryType = new Dictionary<Type, PreparedIncrementalTableUpdate>(
                TypeNameComparer.Instance);

            for (int changeIndex = 0; changeIndex < changes.Count; changeIndex++)
            {
                var change = changes[changeIndex];

                ConfigTableDefinition definition = null;
                for (int i = 0; i < tables.Count; i++)
                {
                    var t = tables[i];
                    if (t.FileWithoutExt == change.TableName || t.FilePath == change.TableName)
                    {
                        definition = t;
                        break;
                    }
                }

                if (definition == null)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                        $"Table not found for incremental change: {change.TableName}");
                    if (publishResult) ConfigReloadBus.Publish(fail);
                    return fail;
                }

                try
                {
                    if (change.IsDeleted)
                    {
                        if (preparedByEntryType.ContainsKey(definition.EntryType)
                            || _tables.ContainsKey(definition.EntryType)
                            || _dtoTables.ContainsKey(definition.DtoType))
                        {
                            var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                                $"Table deletion requires full reload: {change.TableName}");
                            if (publishResult) ConfigReloadBus.Publish(fail);
                            return fail;
                        }

                        continue;
                    }

                    Array arr = null;
                    if (change.Bytes != null)
                    {
                        arr = _deserializer.DeserializeBytes(change.Bytes, definition.DtoType);
                    }
                    else if (change.Text != null)
                    {
                        arr = _deserializer.DeserializeText(change.Text, definition.DtoType);
                    }

                    var nextDtoTable = ConfigTableMaterializer.CreateDtoTableFromDtos(definition, arr);
                    var nextEntryTable = ConfigTableMaterializer.CreateAndPopulateTable(definition, arr);
                    ConfigTableMaterializer.CollectChangedIds(definition, arr, allChangedIds);

                    if (!preparedByEntryType.TryGetValue(definition.EntryType, out var prepared))
                    {
                        var replacesExisting = _tables.TryGetValue(
                            definition.EntryType,
                            out var existingEntryTable);
                        object existingDtoTable = null;
                        if (replacesExisting)
                        {
                            replacesExisting = _dtoTables.TryGetValue(
                                definition.DtoType,
                                out existingDtoTable);
                        }
                        prepared = new PreparedIncrementalTableUpdate(
                            definition,
                            replacesExisting,
                            existingDtoTable,
                            existingEntryTable);
                        preparedByEntryType.Add(definition.EntryType, prepared);
                        preparedUpdates.Add(prepared);
                    }

                    prepared.NextDtoTable = nextDtoTable;
                    prepared.NextEntryTable = nextEntryTable;
                }
                catch (Exception ex)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                        $"Failed to reload incrementally: {change.TableName}. {ex.Message}");
                    if (publishResult) ConfigReloadBus.Publish(fail);
                    return fail;
                }
            }

            try
            {
                for (var i = 0; i < preparedUpdates.Count; i++)
                {
                    preparedUpdates[i].ValidateCommitTargets();
                }
            }
            catch (Exception ex)
            {
                var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                    $"Failed to prepare incremental commit. {ex.Message}");
                if (publishResult) ConfigReloadBus.Publish(fail);
                return fail;
            }

            for (var i = 0; i < preparedUpdates.Count; i++)
            {
                preparedUpdates[i].Commit(_tables, _dtoTables);
            }

            _version++;
            var changedIdsList = allChangedIds.Count > 0 ? new List<int>(allChangedIds) : null;
            var success = ConfigReloadResult.Success(DefaultKey, _version, fullReload: false,
                changedIds: changedIdsList);
            if (publishResult) ConfigReloadBus.Publish(success);
            return success;
        }

        /// <summary>
        /// 检查表定义是否为空或路径是否已登记；当前方法不把新表写入注册表。
        /// </summary>
        public void RegisterTable(ConfigTableDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));

            var tables = _registry.Tables;
            for (int i = 0; i < tables.Count; i++)
            {
                if (tables[i].FilePath == definition.FilePath)
                {
                    throw new InvalidOperationException($"Table already registered: {definition.FilePath}");
                }
            }

        }

        #endregion

        #region Internal Classes

        /// <summary>
        /// DTO 表实现，存储原始 DTO 对象
        /// </summary>
        internal sealed class DtoTable<TDto> : IDtoTable<TDto>, IConfigTableContentReplacer
            where TDto : class
        {
            private readonly Dictionary<int, TDto> _byId = new Dictionary<int, TDto>();
            private readonly Func<TDto, int> _keySelector;

            public DtoTable()
            {
            }

            internal DtoTable(Func<TDto, int> keySelector)
            {
                _keySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
            }

            public int Count => _byId.Count;

            public void Add(object dto)
            {
                if (dto == null) return;
                var typedDto = (TDto)dto;
                var id = _keySelector != null ? _keySelector(typedDto) : ReadId(dto);
                _byId[id] = typedDto;
            }

            public void Clear()
            {
                _byId.Clear();
            }

            internal void ReplaceWith(DtoTable<TDto> source)
            {
                if (source == null) throw new ArgumentNullException(nameof(source));
                _byId.Clear();
                foreach (var pair in source._byId)
                {
                    _byId[pair.Key] = pair.Value;
                }
            }

            void IConfigTableContentReplacer.ReplaceContentsFrom(object source)
            {
                if (!(source is DtoTable<TDto> typedSource))
                    throw new InvalidOperationException($"Unexpected replacement table type for {typeof(TDto).FullName}.");
                ReplaceWith(typedSource);
            }

            public TDto Get(int id)
            {
                return _byId.TryGetValue(id, out var dto)
                    ? dto
                    : throw new KeyNotFoundException($"Dto not found: type={typeof(TDto).Name} id={id}");
            }

            public bool TryGet(int id, out TDto dto) => _byId.TryGetValue(id, out dto);

            public IEnumerable<TDto> All() => _byId.Values;

            private static int ReadId(object dto)
            {
                var type = dto.GetType();
                var field = type.GetField("Id");
                if (field != null && field.FieldType == typeof(int)) return (int)field.GetValue(dto);
                var property = type.GetProperty("Id");
                if (property != null && property.PropertyType == typeof(int)) return (int)property.GetValue(dto);

                /*
                 * 找不到整数标识时，兼容以整数编码为键的数据类型。
                 */
                field = type.GetField("Code");
                if (field != null && field.FieldType == typeof(int)) return (int)field.GetValue(dto);
                property = type.GetProperty("Code");
                if (property != null && property.PropertyType == typeof(int)) return (int)property.GetValue(dto);

                throw new InvalidOperationException($"DTO must have int Id or Code field/property. type={type.FullName}");
            }
        }

        #endregion
    }
}

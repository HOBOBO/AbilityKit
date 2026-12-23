using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 提供配置数据库的全量装载入口；预先构建表，成功后替换数据库中的表对象。
    /// </summary>
    public partial class ConfigDatabase
    {
        /// <summary>
        /// 从数据源严格加载配置；遇到无法读取的表时保留原数据库。
        /// </summary>
        public ConfigReloadResult Load(IConfigSource source, string basePath = null)
        {
            return Reload(source, basePath);
        }

        /// <summary>
        /// 从数据源加载配置；非严格模式为无法读取的表构建空表。
        /// </summary>
        public ConfigReloadResult Load(IConfigSource source, string basePath, bool strict)
        {
            return Reload(source, basePath, strict);
        }

        /// <summary>
        /// 从数据源严格重载配置；全部表就绪后才替换原数据库。
        /// </summary>
        public ConfigReloadResult Reload(IConfigSource source, string basePath = null)
        {
            return Reload(source, basePath, strict: true);
        }

        /// <summary>
        /// 按完整路径字节、完整路径文本、原始表路径文本的顺序查找并解析输入。
        /// </summary>
        /// <remarks>
        /// 当前候选解码失败也会继续尝试下一候选；没有可用数据时，严格模式保留旧表并返回失败，
        /// 非严格模式为该表创建空表。提交成功后旧表引用不会随数据库更新。
        /// </remarks>
        public ConfigReloadResult Reload(IConfigSource source, string basePath, bool strict)
        {
            if (source == null)
            {
                return ConfigReloadResult.Fail(DefaultKey, _version, "Config source is null");
            }

            var tables = _registry.Tables;
            var prepared = new PreparedFullReload();

            for (int i = 0; i < tables.Count; i++)
            {
                var definition = tables[i];
                var fullPath = ConfigLoadInputs.GetFullPath(basePath, definition.FilePath);

                if (!ConfigLoadInputs.TryReadSource(source, _deserializer, fullPath, definition, out var arr))
                {
                    if (strict)
                    {
                        var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                            $"Config not found: {definition.FilePath}");
                        ConfigReloadBus.Publish(fail);
                        return fail;
                    }

                    arr = Array.CreateInstance(definition.DtoType, 0);
                }

                prepared.Add(definition, arr);
            }

            return CommitFullReload(prepared);
        }

        /// <summary>
        /// 从字典加载配置
        /// </summary>
        public ConfigReloadResult LoadFromTexts(IReadOnlyDictionary<string, string> texts, string basePath = null)
        {
            return ReloadFromTexts(texts, basePath);
        }

        /// <summary>
        /// 按完整路径、原始表路径查找非空文本；缺表或解析异常时返回失败，保留旧表。
        /// </summary>
        public ConfigReloadResult ReloadFromTexts(IReadOnlyDictionary<string, string> texts, string basePath = null)
        {
            if (texts == null)
            {
                return ConfigReloadResult.Fail(DefaultKey, _version, "Texts dictionary is null");
            }

            var tables = _registry.Tables;
            var prepared = new PreparedFullReload();

            for (int i = 0; i < tables.Count; i++)
            {
                var definition = tables[i];
                var fullPath = ConfigLoadInputs.GetFullPath(basePath, definition.FilePath);

                if (!ConfigLoadInputs.TryGetText(texts, fullPath, definition.FilePath, out var json) || string.IsNullOrEmpty(json))
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                        $"Config json not found: {definition.FilePath}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }

                Array arr;
                try
                {
                    arr = _deserializer.DeserializeText(json, definition.DtoType);
                }
                catch (Exception ex)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                        $"Failed to deserialize: {definition.FilePath}. {ex.Message}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }

                prepared.Add(definition, arr);
            }

            return CommitFullReload(prepared);
        }

        #region Bytes Loading

        /// <summary>
        /// 从字节字典加载配置
        /// </summary>
        public ConfigReloadResult LoadFromBytes(IReadOnlyDictionary<string, byte[]> bytesByKey, string basePath = null)
        {
            return ReloadFromBytes(bytesByKey, basePath);
        }

        /// <summary>
        /// 按完整路径优先查找字节键，仅在键缺失时回退到原始路径；空字节或解析失败不提交。
        /// </summary>
        public ConfigReloadResult ReloadFromBytes(IReadOnlyDictionary<string, byte[]> bytesByKey, string basePath = null)
        {
            if (bytesByKey == null)
            {
                var fail = ConfigReloadResult.Fail(DefaultKey, _version, "Bytes dictionary is null");
                ConfigReloadBus.Publish(fail);
                return fail;
            }

            var prepared = new PreparedFullReload();

            var tables = _registry.Tables;
            for (int i = 0; i < tables.Count; i++)
            {
                var definition = tables[i];
                var fullPath = ConfigLoadInputs.GetFullPath(basePath, definition.FilePath);

                if (!ConfigLoadInputs.TryGetBytes(bytesByKey, fullPath, definition.FilePath, out var bytes) || bytes == null || bytes.Length == 0)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"Config bytes not found: {fullPath}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }

                Array arr;
                try
                {
                    arr = _deserializer.DeserializeBytes(bytes, definition.DtoType);
                }
                catch (Exception ex)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"Failed to parse config bytes: {fullPath}. {ex.Message}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }

                prepared.Add(definition, arr);
            }

            return CommitFullReload(prepared);
        }

        #endregion

        #region Mixed Loading

        /// <summary>
        /// 从混合源（字节+文本）加载配置
        /// </summary>
        public ConfigReloadResult LoadFromMixed(
            IReadOnlyDictionary<string, byte[]> bytesByKey,
            IReadOnlyDictionary<string, string> textsByKey,
            string bytesBasePath = null,
            string textsBasePath = null,
            bool strict = true)
        {
            return ReloadFromMixed(bytesByKey, textsByKey, bytesBasePath, textsBasePath, strict);
        }

        /// <summary>
        /// 从字节和文本字典全量重载；有非空字节时优先解析字节，不在解析失败后回退到文本。
        /// </summary>
        /// <remarks>缺少可用输入时严格模式失败，非严格模式创建空表；非严格模式不放宽解析错误。</remarks>
        public ConfigReloadResult ReloadFromMixed(
            IReadOnlyDictionary<string, byte[]> bytesByKey,
            IReadOnlyDictionary<string, string> textsByKey,
            string bytesBasePath = null,
            string textsBasePath = null,
            bool strict = true)
        {
            if (bytesByKey == null || textsByKey == null)
            {
                var fail = ConfigReloadResult.Fail(DefaultKey, _version, "Bytes or texts dictionary is null");
                ConfigReloadBus.Publish(fail);
                return fail;
            }

            var prepared = new PreparedFullReload();

            var tables = _registry.Tables;
            for (int i = 0; i < tables.Count; i++)
            {
                var definition = tables[i];
                var bytesFullPath = ConfigLoadInputs.GetFullPath(bytesBasePath, definition.FilePath);
                var textsFullPath = ConfigLoadInputs.GetFullPath(textsBasePath, definition.FilePath);

                Array arr;
                try
                {
                    if (ConfigLoadInputs.TryGetBytes(bytesByKey, bytesFullPath, definition.FilePath, out var bytes) && bytes != null && bytes.Length > 0)
                    {
                        arr = _deserializer.DeserializeBytes(bytes, definition.DtoType);
                    }
                    else if (ConfigLoadInputs.TryGetText(textsByKey, textsFullPath, definition.FilePath, out var text) && !string.IsNullOrEmpty(text))
                    {
                        arr = _deserializer.DeserializeText(text, definition.DtoType);
                    }
                    else
                    {
                        if (strict)
                        {
                            var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"Config not found (bytes/texts): {definition.FilePath}");
                            ConfigReloadBus.Publish(fail);
                            return fail;
                        }

                        arr = Array.CreateInstance(definition.DtoType, 0);
                    }

                    prepared.Add(definition, arr);
                }
                catch (Exception ex)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"Failed to parse config (mixed): {definition.FilePath}. {ex.Message}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }
            }

            return CommitFullReload(prepared);
        }

        #endregion

        #region Groups Loading

        /// <summary>
        /// 从配置组加载配置
        /// </summary>
        public ConfigReloadResult LoadFromGroups(IReadOnlyList<IConfigGroup> groups)
        {
            return ReloadFromGroups(groups);
        }

        /// <summary>
        /// 全量加载各组声明的表；声明组找不到输入时按顺序查找后续组，始终由声明组反序列化。
        /// </summary>
        public ConfigReloadResult ReloadFromGroups(IReadOnlyList<IConfigGroup> groups)
        {
            if (groups == null || groups.Count == 0)
            {
                var fail = ConfigReloadResult.Fail(DefaultKey, _version, "No config groups provided");
                ConfigReloadBus.Publish(fail);
                return fail;
            }

            var prepared = new PreparedFullReload();

            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                var group = groups[groupIndex];

                for (int i = 0; i < group.Tables.Count; i++)
                {
                    var entry = group.Tables[i];

                    byte[] bytes;
                    string text;
                    bool found;
#if NET10_0_OR_GREATER
                    using (AbilityKit.Diagnostics.ThreadStage.Begin("config.read"))
#endif
                        found = ConfigLoadInputs.TryReadGroup(groups, groupIndex, group, entry.FilePath, out bytes, out text);
                    if (!found)
                    {
                        var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                            $"Config not found: {entry.FilePath} in any group");
                        ConfigReloadBus.Publish(fail);
                        return fail;
                    }

                    Array arr;
                    try
                    {
                        if (bytes != null && bytes.Length > 0)
                        {
#if NET10_0_OR_GREATER
                            using var decode = AbilityKit.Diagnostics.ThreadStage.Begin("config.binary");
#endif
                            arr = group.Deserializer.DeserializeFromBytes(bytes, entry.DtoType);
                        }
                        else if (!string.IsNullOrEmpty(text))
                        {
#if NET10_0_OR_GREATER
                            using var decode = AbilityKit.Diagnostics.ThreadStage.Begin("config.text");
#endif
                            arr = group.Deserializer.DeserializeFromText(text, entry.DtoType);
                        }
                        else
                        {
                            var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                                $"Config data is empty: {entry.FilePath}");
                            ConfigReloadBus.Publish(fail);
                            return fail;
                        }
                    }
                    catch (Exception ex)
                    {
                        var fail = ConfigReloadResult.Fail(DefaultKey, _version,
                            $"Failed to deserialize: {entry.FilePath}. {ex.Message}");
                        ConfigReloadBus.Publish(fail);
                        return fail;
                    }

                    prepared.Add(entry, arr);
                }
            }

#if NET10_0_OR_GREATER
            using var publish = AbilityKit.Diagnostics.ThreadStage.Begin("config.publish");
#endif
            return CommitFullReload(prepared);
        }

        #endregion

        #region DTO Array Loading

        /// <summary>
        /// 以元素类型匹配的 DTO 数组构建全量配置表。
        /// </summary>
        public ConfigReloadResult LoadFromDtoArrays(IReadOnlyDictionary<Type, Array> dtoArraysByType, bool strict = true)
        {
            return ReloadFromDtoArrays(dtoArraysByType, strict);
        }

        /// <summary>
        /// 通过 DTO 数组重载全量配置；非严格模式允许缺失数组，不允许元素类型不匹配。
        /// </summary>
        public ConfigReloadResult ReloadFromDtoArrays(IReadOnlyDictionary<Type, Array> dtoArraysByType, bool strict = true)
        {
            if (dtoArraysByType == null)
            {
                var fail = ConfigReloadResult.Fail(DefaultKey, _version, "DTO array dictionary is null");
                ConfigReloadBus.Publish(fail);
                return fail;
            }

            var prepared = new PreparedFullReload();

            var tables = _registry.Tables;
            for (int i = 0; i < tables.Count; i++)
            {
                var definition = tables[i];

                if (!dtoArraysByType.TryGetValue(definition.DtoType, out var arr) || arr == null)
                {
                    if (strict)
                    {
                        var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"DTO array not found: {definition.DtoType.FullName}");
                        ConfigReloadBus.Publish(fail);
                        return fail;
                    }

                    arr = Array.CreateInstance(definition.DtoType, 0);
                }

                if (arr.GetType().GetElementType() != definition.DtoType)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"DTO array type mismatch: expected {definition.DtoType.FullName}, actual {arr.GetType().FullName}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }

                try
                {
                    prepared.Add(definition, arr);
                }
                catch (Exception ex)
                {
                    var fail = ConfigReloadResult.Fail(DefaultKey, _version, $"Failed to build config from DTO array: {definition.DtoType.FullName}. {ex.Message}");
                    ConfigReloadBus.Publish(fail);
                    return fail;
                }
            }

            return CommitFullReload(prepared);
        }

        #endregion

        private ConfigReloadResult CommitFullReload(PreparedFullReload prepared)
        {
            _tables.Clear();
            foreach (var kv in prepared.EntryTables)
            {
                _tables[kv.Key] = kv.Value;
            }

            _dtoTables.Clear();
            foreach (var kv in prepared.DtoTables)
            {
                _dtoTables[kv.Key] = kv.Value;
            }

            _version++;
            var success = ConfigReloadResult.Success(DefaultKey, _version, fullReload: true, changedIds: null);
            ConfigReloadBus.Publish(success);
            return success;
        }

        /// <summary>
        /// 保存本次重载构建的表，直到全部输入就绪才交给数据库替换。
        /// </summary>
        private sealed class PreparedFullReload
        {
            internal readonly Dictionary<Type, object> EntryTables =
                new Dictionary<Type, object>(TypeNameComparer.Instance);
            internal readonly Dictionary<Type, object> DtoTables =
                new Dictionary<Type, object>(TypeNameComparer.Instance);

            internal void Add(ConfigTableDefinition definition, Array dtos)
            {
#if NET10_0_OR_GREATER
                using (AbilityKit.Diagnostics.ThreadStage.Begin("config.dtoTable"))
#endif
                    DtoTables[definition.DtoType] = ConfigTableMaterializer.CreateDtoTableFromDtos(definition, dtos);
#if NET10_0_OR_GREATER
                using (AbilityKit.Diagnostics.ThreadStage.Begin("config.entryTable"))
#endif
                    EntryTables[definition.EntryType] = ConfigTableMaterializer.CreateAndPopulateTable(definition, dtos);
            }
        }
    }
}

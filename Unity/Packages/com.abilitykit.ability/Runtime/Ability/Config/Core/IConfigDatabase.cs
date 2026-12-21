using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 配置表接口，提供按 ID 查询配置的能力
    /// </summary>
    /// <typeparam name="TEntry">配置条目类型</typeparam>
    public interface IConfigTable<TEntry> where TEntry : class
    {
        /// <summary>
        /// 配置条目数量
        /// </summary>
        int Count { get; }

        /// <summary>
        /// 根据 ID 获取配置条目
        /// </summary>
        TEntry Get(int id);

        /// <summary>
        /// 尝试获取配置条目
        /// </summary>
        bool TryGet(int id, out TEntry entry);

        /// <summary>
        /// 获取所有配置条目
        /// </summary>
        IEnumerable<TEntry> All();
    }

    /// <summary>
    /// 配置数据库接口，提供统一的配置存储和查询
    /// </summary>
    public interface IConfigDatabase
    {
        /// <summary>
        /// 当前已提交的数据版本；失败的加载不会推进版本。
        /// </summary>
        long Version { get; }

        /// <summary>
        /// 获取配置表
        /// </summary>
        IConfigTable<TEntry> GetTable<TEntry>() where TEntry : class;

        /// <summary>
        /// 尝试获取配置表
        /// </summary>
        bool TryGetTable<TEntry>(out IConfigTable<TEntry> table) where TEntry : class;

        /// <summary>
        /// 从数据源严格加载完整表集；无法读取所需表时保留旧表。
        /// </summary>
        ConfigReloadResult Load(IConfigSource source, string basePath = null);

        /// <summary>
        /// 从数据源严格重载；全量成功提交会替换表对象，调用方需要重新取得旧表的引用。
        /// </summary>
        ConfigReloadResult Reload(IConfigSource source, string basePath = null);
    }

    /// <summary>
    /// 配置重新加载结果
    /// </summary>
    public readonly struct ConfigReloadResult
    {
        /// <summary>
        /// 区分配置来源或发布范围的键；构造时空引用转换为空字符串。
        /// </summary>
        public readonly string Key;
        /// <summary>
        /// 发布方报告的版本；配置数据库在失败结果中保留提交前版本。
        /// </summary>
        public readonly long Version;
        /// <summary>
        /// 指示本次操作是否成功，不单独表示版本已经变化。
        /// </summary>
        public readonly bool Succeeded;
        /// <summary>
        /// 成功结果的全量重载标记；失败工厂固定设为真，不能据此判断失败操作的类型。
        /// </summary>
        public readonly bool FullReload;
        /// <summary>
        /// 发布方给出的条目标识集合，可为空；数据库的增量结果收集提交输入的键，不提供逐条差异。
        /// </summary>
        public readonly IReadOnlyList<int> ChangedIds;
        /// <summary>
        /// 失败说明；成功工厂置空。
        /// </summary>
        public readonly string Error;

        /// <summary>
        /// 按发布方给定的状态组装结果，不复制标识集合；空来源键转为空字符串。
        /// </summary>
        public ConfigReloadResult(string key, long version, bool succeeded, bool fullReload, IReadOnlyList<int> changedIds, string error)
        {
            Key = key ?? string.Empty;
            Version = version;
            Succeeded = succeeded;
            FullReload = fullReload;
            ChangedIds = changedIds;
            Error = error;
        }

        /// <summary>
        /// 创建无错误说明的成功结果；全量标记和条目标识由调用方指定。
        /// </summary>
        public static ConfigReloadResult Success(string key, long version, bool fullReload, IReadOnlyList<int> changedIds)
        {
            return new ConfigReloadResult(key, version, succeeded: true, fullReload: fullReload, changedIds: changedIds, error: null);
        }

        /// <summary>
        /// 创建失败结果，保留传入版本，不携带条目标识，全量标记固定为真。
        /// </summary>
        public static ConfigReloadResult Fail(string key, long version, string error)
        {
            return new ConfigReloadResult(key, version, succeeded: false, fullReload: true, changedIds: null, error: error);
        }
    }

    /// <summary>
    /// 配置重新加载结果发布总线
    /// </summary>
    public static class ConfigReloadBus
    {
        private static Action<ConfigReloadResult> _onPublished;

        /// <summary>
        /// 订阅配置数据库结果通知；回调由发布方在当前调用线程调用。
        /// </summary>
        public static event Action<ConfigReloadResult> OnPublished
        {
            add => _onPublished += value;
            remove => _onPublished -= value;
        }

        /// <summary>
        /// 将结果直接通知当前订阅方；不捕获订阅方异常，也不执行配置提交。
        /// </summary>
        public static void Publish(ConfigReloadResult result)
        {
            _onPublished?.Invoke(result);
        }
    }
}

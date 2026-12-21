using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 宿主侧热更新结果；与配置数据库命名空间下的同名结果是不同类型。
    /// </summary>
    public readonly struct ConfigReloadResult
    {
        /// <summary>
        /// 发布方指定的配置来源或作用范围；空引用归为空字符串。
        /// </summary>
        public readonly string Key;
        /// <summary>
        /// 宿主报告的配置版本，由发布方提供。
        /// </summary>
        public readonly long Version;
        /// <summary>
        /// 指示热更新操作是否成功。
        /// </summary>
        public readonly bool Succeeded;
        /// <summary>
        /// 成功时区分全量与增量；失败工厂固定设为真，不表示失败操作一定是全量重载。
        /// </summary>
        public readonly bool FullReload;
        /// <summary>
        /// 宿主提供的相关条目标识列表，可为空，不要求提供精确差异。
        /// </summary>
        public readonly IReadOnlyList<int> ChangedIds;
        /// <summary>
        /// 失败原因；成功工厂置空。
        /// </summary>
        public readonly string Error;

        /// <summary>
        /// 构造宿主结果，保留条目标识列表引用并规范化空来源键。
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
        /// 以给定版本和范围创建成功结果，不携带错误说明。
        /// </summary>
        public static ConfigReloadResult Success(string key, long version, bool fullReload, IReadOnlyList<int> changedIds)
        {
            return new ConfigReloadResult(key, version, succeeded: true, fullReload: fullReload, changedIds: changedIds, error: null);
        }

        /// <summary>
        /// 以给定版本和错误创建失败结果，不携带条目标识，全量标记固定为真。
        /// </summary>
        public static ConfigReloadResult Fail(string key, long version, string error)
        {
            return new ConfigReloadResult(key, version, succeeded: false, fullReload: true, changedIds: null, error: error);
        }
    }
}

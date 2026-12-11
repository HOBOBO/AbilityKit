using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 保存黑板域名到板标识的本地映射。
    /// </summary>
    public sealed class DictionaryBlackboardDomainResolver : IBlackboardDomainResolver
    {
        private readonly Dictionary<string, int> _map;

        /// <summary>
        /// 初始化域名映射存储；登记由宿主显式完成。
        /// </summary>
        public DictionaryBlackboardDomainResolver(int capacity = 16)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _map = new Dictionary<string, int>(capacity, StringComparer.Ordinal);
        }

        /// <summary>
        /// 将已登记的域标识转为板标识；未知域返回 false。
        /// </summary>
        public bool TryResolveBoardId<TCtx>(in ExecCtx<TCtx> ctx, string domainId, out int boardId)
        {
            if (domainId == null)
            {
                boardId = 0;
                return false;
            }

            return _map.TryGetValue(domainId, out boardId) && boardId != 0;
        }

        /// <summary>
        /// 添加或替换解析映射；不迁移被替换的实例数据。
        /// </summary>
        public void Register(string domainId, int boardId)
        {
            if (string.IsNullOrEmpty(domainId)) throw new ArgumentNullException(nameof(domainId));
            if (boardId == 0) throw new ArgumentOutOfRangeException(nameof(boardId), "boardId must not be 0");
            _map[domainId] = boardId;
        }

        /// <summary>
        /// 移除指定映射；以返回值报告是否存在该映射。
        /// </summary>
        public bool Unregister(string domainId)
        {
            if (string.IsNullOrEmpty(domainId)) return false;
            return _map.Remove(domainId);
        }

        /// <summary>
        /// 清除当前解析器的所有本地映射。
        /// </summary>
        public void Clear()
        {
            _map.Clear();
        }
    }
}

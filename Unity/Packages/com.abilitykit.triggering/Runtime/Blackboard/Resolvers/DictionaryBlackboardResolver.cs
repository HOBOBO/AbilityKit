using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 在实例字典中保存板标识到黑板对象的映射，不复制板对象。
    /// </summary>
    public sealed class DictionaryBlackboardResolver : IMutableBlackboardResolver
    {
        private readonly Dictionary<int, IBlackboard> _map;

        /// <summary>
        /// 创建预留指定容量的空解析器，容量不是注册数量限制。
        /// </summary>
        public DictionaryBlackboardResolver(int capacity = 16)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _map = new Dictionary<int, IBlackboard>(capacity);
        }

        /// <summary>
        /// 查询指定板标识对应的运行时实例，未找到时返回 false。
        /// </summary>
        public bool TryResolve(int boardId, out IBlackboard blackboard)
        {
            return _map.TryGetValue(boardId, out blackboard);
        }

        /// <summary>
        /// 添加或替换解析映射；不迁移被替换的实例数据。
        /// </summary>
        public void Register(int boardId, IBlackboard blackboard)
        {
            if (blackboard == null) throw new ArgumentNullException(nameof(blackboard));
            _map[boardId] = blackboard;
        }

        /// <summary>
        /// 移除指定映射；以返回值报告是否存在该映射。
        /// </summary>
        public bool Unregister(int boardId)
        {
            return _map.Remove(boardId);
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

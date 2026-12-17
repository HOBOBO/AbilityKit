using System;
using System.Collections.Generic;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 默认的组件类型注册表实现。
    /// 实例内的类型登记和查找受锁保护，编号随首次登记顺序产生。
    /// 编号属于当前注册表，不应当作跨进程协议值。
    /// </summary>
    public sealed class ComponentRegistry : IComponentRegistry
    {
        private static ComponentRegistry _shared;

        /// <summary>
        /// 全局共享的组件注册表实例。
        /// 未显式传入注册表的世界使用此入口；首次访问时延迟创建实例。
        /// </summary>
        public static ComponentRegistry Shared
        {
            get
            {
                if (_shared == null)
                {
                    _shared = new ComponentRegistry();
                }
                return _shared;
            }
        }

        private readonly object _lock = new object();
        private readonly Dictionary<Type, int> _ids = new Dictionary<Type, int>();
        private readonly Dictionary<int, Type> _types = new Dictionary<int, Type>();
        private int _nextId = 1;

        /// <summary>
        /// 按泛型实参获取编号，类型尚未登记时会追加登记。
        /// </summary>
        public int GetId<T>()
        {
            return GetId(typeof(T));
        }

        /// <summary>
        /// 返回已有编号或从一开始分配下一个编号；空类型参数不被接受。
        /// </summary>
        public int GetId(Type type)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));

            lock (_lock)
            {
                if (_ids.TryGetValue(type, out var id)) return id;
                id = _nextId++;
                _ids.Add(type, id);
                _types[id] = type;
                return id;
            }
        }

        /// <summary>
        /// 尝试反查已登记编号；未命中时返回假并输出空引用。
        /// </summary>
        public bool TryGetType(int typeId, out Type type)
        {
            lock (_lock)
            {
                return _types.TryGetValue(typeId, out type);
            }
        }

        /// <summary>
        /// 反查已登记编号；编号未知时抛出 KeyNotFoundException。
        /// </summary>
        public Type GetType(int typeId)
        {
            if (TryGetType(typeId, out var type)) return type;
            throw new KeyNotFoundException($"Unknown component typeId: {typeId}");
        }

        /// <summary>
        /// 获取下一个待分配编号；从一开始编号，因此不是已登记类型的实际数量。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _nextId;
                }
            }
        }

        /// <summary>
        /// 在锁内复制已登记类型，返回可独立枚举的快照，不保证顺序。
        /// </summary>
        public IReadOnlyList<Type> GetAllTypes()
        {
            lock (_lock)
            {
                var result = new List<Type>(_ids.Keys);
                return result;
            }
        }
    }
}

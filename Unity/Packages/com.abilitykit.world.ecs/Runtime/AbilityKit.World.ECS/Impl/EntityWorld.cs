using System;
using System.Collections.Generic;
using UnityEngine;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 轻量级实体组件世界。
    /// 使用带版本的实体槽位、组件索引和父子列表保存世界数据。
    /// 世界操作应串行执行；索引池自身的并发能力不代表整个世界可并行修改。
    /// 查询借用候选索引列表，访问时检查当前存活状态和组件；它不是世界快照。
    /// </summary>
    public sealed class EntityWorld : IECWorld
    {
        #region 字段

        private readonly IComponentRegistry _componentRegistry;
        private readonly IWorldEventBus _events;
        private readonly int _maxCapacity;
        private readonly Action<string> _logHandler;

        /*
         * 实体数据存储
         */
        private int[] _versions = Array.Empty<int>();
        private bool[] _alive = Array.Empty<bool>();
        private int[] _parentIndex = Array.Empty<int>();
        private object[][] _components = Array.Empty<object[]>();
        private List<int>[] _children = Array.Empty<List<int>>();
        private List<int>[] _childIds = Array.Empty<List<int>>();
        private Dictionary<int, int>[] _childIdToIndex = Array.Empty<Dictionary<int, int>>();

#if UNITY_EDITOR || DEBUG
        private string[] _names = Array.Empty<string>();
#endif

        /*
         * 空闲索引池（线程安全）
         */
        private readonly System.Collections.Concurrent.ConcurrentStack<int> _freeIndices;
        private int _nextEntityIndex;

        /*
         * 组件索引（类型ID -> 实体索引集合）
         */
        private readonly Dictionary<int, HashSet<int>> _componentIndex;

        /*
         * 列表对象池（用于查询快照）
         */
        private readonly Pool<List<int>> _listPool;

        /*
         * 统计
         */
        private int _aliveCount;

        #endregion

        #region 构造函数

        /// <summary>
        /// 创建实体世界。
        /// </summary>
        /// <param name="initialCapacity">初始容量，默认64。</param>
        /// <param name="maxCapacity">最大容量，默认int.MaxValue。</param>
        /// <param name="componentRegistry">组件注册表，null则使用全局共享注册表以确保类型ID一致性。</param>
        /// <param name="eventBus">事件总线，null则创建默认实例。</param>
        /// <param name="logHandler">日志处理器。</param>
        public EntityWorld(
            int initialCapacity = 64,
            int maxCapacity = int.MaxValue,
            IComponentRegistry componentRegistry = null,
            IWorldEventBus eventBus = null,
            Action<string> logHandler = null)
        {
            if (initialCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(initialCapacity));
            if (maxCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(maxCapacity));
            _maxCapacity = maxCapacity;
            _logHandler = logHandler;
            _componentRegistry = componentRegistry ?? ComponentRegistry.Shared;
            _events = eventBus ?? new WorldEventBus();
            _freeIndices = new System.Collections.Concurrent.ConcurrentStack<int>();
            _componentIndex = new Dictionary<int, HashSet<int>>();

            _listPool = Pool<List<int>>.Create(
                factory: () => new List<int>(16),
                onRelease: list => list.Clear(),
                defaultCapacity: 16,
                maxSize: 256
            );

            Allocate(Math.Min(initialCapacity, maxCapacity));
        }

        #endregion

        #region IECWorld 成员

        /// <summary>
        /// 获取构造时注入或由世界创建的事件总线。
        /// </summary>
        public IWorldEventBus Events => _events;
        /// <summary>
        /// 获取当前存活的实体数量，不含空闲槽位。
        /// </summary>
        public int AliveCount => _aliveCount;
        /// <summary>
        /// 获取已分配的槽位总数，包含空闲槽位和未使用的容量。
        /// </summary>
        public int TotalCapacity => _versions.Length;

        /// <summary>
        /// 分配实体槽位并发布创建事件，返回无名称实体的句柄。
        /// </summary>
        public IEntity Create()
        {
            var id = AllocateEntity();
            var entity = new IEntity(this, id);
            _events.Publish(new EntityCreated(id, entity, null));
            return entity;
        }

        /// <summary>
        /// 创建实体并在创建事件中附带名称；名称仅在编辑器或调试构建中留存。
        /// </summary>
        public IEntity Create(string name)
        {
            var id = AllocateEntity();
            var entity = new IEntity(this, id);

#if UNITY_EDITOR || DEBUG
            _names[id.Index] = name;
#endif

            _events.Publish(new EntityCreated(id, entity, name));
            return entity;
        }

        /// <summary>
        /// 先创建实体，再尝试挂到指定父级；创建事件早于层级更新。
        /// </summary>
        public IEntity CreateChild(IEntity parent)
        {
            var child = Create();
            SetParent(child.Id, parent.Id);
            return child;
        }

        /// <summary>
        /// 先创建实体，再尝试按逻辑子编号挂接；挂接抛出异常时不回滚创建。
        /// </summary>
        public IEntity CreateChild(IEntity parent, int logicalChildId)
        {
            var child = Create();
            SetParent(child.Id, parent.Id, logicalChildId);
            return child;
        }

        /// <summary>
        /// 忽略无效标识；销毁指定实体，将直接子实体解除挂接但保留存活。
        /// </summary>
        public void Destroy(IEntityId id)
        {
            if (!TryValidateId(id)) return;
            InternalDestroy(id, recursive: false);
        }

        /// <summary>
        /// 忽略无效标识；沿父子树先销毁存活子实体，再销毁指定实体。
        /// </summary>
        public void DestroyRecursive(IEntityId id)
        {
            if (!TryValidateId(id)) return;
            InternalDestroy(id, recursive: true);
        }

        /// <summary>
        /// 检查槽位范围、存活位和版本是否匹配，不检查标识的世界来源。
        /// </summary>
        public bool IsAlive(IEntityId id)
        {
            if (id.Index < 0 || id.Index >= _versions.Length) return false;
            return _alive[id.Index] && _versions[id.Index] == id.Version;
        }

        /// <summary>
        /// 将存活标识包装成当前世界的句柄；标识无效时抛出 ArgumentException。
        /// </summary>
        public IEntity Wrap(IEntityId id)
        {
            if (!TryValidateId(id))
                throw new ArgumentException($"Invalid entity id: {id}");
            return new IEntity(this, id);
        }

        #endregion

        #region 组件操作

        /// <summary>
        /// 为存活实体设置值组件，提交后发布组件设置事件；无效标识不写入。
        /// </summary>
        public void SetComponent<T>(IEntityId id, T component) where T : struct
        {
            if (!TryValidateId(id)) return;
            var typeId = _componentRegistry.GetId<T>();
            SetComponentInternal(id.Index, typeId, component);
        }

        /// <summary>
        /// 按泛型类型键设置引用组件；空引用移除该键对应的组件，不处理对象生命周期。
        /// </summary>
        public void SetComponentRef<T>(IEntityId id, T component) where T : class
        {
            if (!TryValidateId(id)) return;
            if (component == null)
            {
                RemoveComponentById(id.Index, _componentRegistry.GetId<T>());
                return;
            }
            var typeId = _componentRegistry.GetId<T>();

            SetComponentInternal(id.Index, typeId, component);
        }

        /// <summary>
        /// 按指定类型键设置或移除引用组件；拒绝空类型、值类型和不可赋给该类型的非空对象。
        /// </summary>
        public void SetComponentRef(IEntityId id, Type componentType, object component)
        {
            if (componentType == null) throw new ArgumentNullException(nameof(componentType));
            if (componentType.IsValueType) throw new ArgumentException("Reference component type must be a class or interface.", nameof(componentType));
            if (!TryValidateId(id)) return;

            var typeId = _componentRegistry.GetId(componentType);
            if (component == null)
            {
                RemoveComponentById(id.Index, typeId);
                return;
            }

            if (!componentType.IsInstanceOfType(component))
            {
                throw new ArgumentException(
                    $"Component instance type '{component.GetType().FullName}' is not assignable to '{componentType.FullName}'.",
                    nameof(component));
            }

            SetComponentInternal(id.Index, typeId, component);
        }

        /// <summary>
        /// 读取值组件副本；实体不存活或未持有组件时抛出 KeyNotFoundException。
        /// </summary>
        public T GetComponent<T>(IEntityId id) where T : struct
        {
            if (!TryGetComponent<T>(id, out T result))
                throw new KeyNotFoundException($"Component {typeof(T)} not found on entity {id}");
            return result;
        }

        /// <summary>
        /// 读取组件引用；实体不存活、缺少组件或类型不匹配时返回空引用。
        /// </summary>
        public T GetComponentRef<T>(IEntityId id) where T : class
        {
            TryGetComponentRef<T>(id, out var result);
            return result;
        }

        /// <summary>
        /// 尝试读取存活实体的值组件副本；失败时输出默认值。
        /// </summary>
        public bool TryGetComponent<T>(IEntityId id, out T component) where T : struct
        {
            component = default(T);
            if (!IsAlive(id)) return false;

            var typeId = _componentRegistry.GetId<T>();
            var store = _components[id.Index];
            if (store == null || typeId >= store.Length) return false;

            if (store[typeId] is T typed)
            {
                component = typed;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 尝试读取存活实体的组件引用；失败时输出空引用。
        /// </summary>
        public bool TryGetComponentRef<T>(IEntityId id, out T component) where T : class
        {
            component = default(T);
            if (!IsAlive(id)) return false;

            var typeId = _componentRegistry.GetId<T>();
            var store = _components[id.Index];
            if (store == null || typeId >= store.Length) return false;

            component = store[typeId] as T;
            return component != null;
        }

        /// <summary>
        /// 判断世界中是否有存活实体拥有指定值组件。
        /// </summary>
        public bool HasComponent<T>() where T : struct
        {
            var typeId = _componentRegistry.GetId<T>();
            if (!_componentIndex.TryGetValue(typeId, out var set) || set.Count == 0) return false;
            foreach (var index in set)
            {
                if (index < 0 || index >= _alive.Length) continue;
                if (!_alive[index]) continue;
                var id = new IEntityId(index, _versions[index]);
                if (IsAlive(id)) return true;
            }
            return false;
        }

        /// <summary>
        /// 从存活实体移除指定值组件；仅实际移除时返回真并发布移除事件。
        /// </summary>
        public bool RemoveComponent<T>(IEntityId id) where T : struct
        {
            if (!TryValidateId(id)) return false;
            return RemoveComponentById(id.Index, _componentRegistry.GetId<T>());
        }

        /// <summary>
        /// 按非空类型键移除组件；实体无效或没有该组件时返回假。
        /// </summary>
        public bool RemoveComponent(IEntityId id, Type componentType)
        {
            if (componentType == null) throw new ArgumentNullException(nameof(componentType));
            if (!TryValidateId(id)) return false;
            return RemoveComponentById(id.Index, _componentRegistry.GetId(componentType));
        }

        #endregion

        #region 查询

        /// <summary>
        /// 创建一个值组件的查询条件；查询结果在遍历时计算。
        /// </summary>
        public EntityQuery<T1> Query<T1>() where T1 : struct
        {
            return new EntityQuery<T1>(_componentRegistry.GetId<T1>(), this);
        }

        /// <summary>
        /// 创建要求同时持有两个值组件的查询条件，不提前遍历实体。
        /// </summary>
        public EntityQuery<T1, T2> Query<T1, T2>() where T1 : struct where T2 : struct
        {
            return new EntityQuery<T1, T2>(
                _componentRegistry.GetId<T1>(),
                _componentRegistry.GetId<T2>(),
                this);
        }

        /// <summary>
        /// 创建要求同时持有三个值组件的查询条件，不提前遍历实体。
        /// </summary>
        public EntityQuery<T1, T2, T3> Query<T1, T2, T3>()
            where T1 : struct where T2 : struct where T3 : struct
        {
            return new EntityQuery<T1, T2, T3>(
                _componentRegistry.GetId<T1>(),
                _componentRegistry.GetId<T2>(),
                _componentRegistry.GetId<T3>(),
                this);
        }

        /// <summary>
        /// 按槽位顺序查找存活实体并同步回调；不冻结实体集合，回调异常向上传播。
        /// </summary>
        public void ForEachAlive(Action<IEntity> visitor)
        {
            for (int i = 0; i < _alive.Length; i++)
            {
                if (!_alive[i]) continue;
                var id = new IEntityId(i, _versions[i]);
                if (!IsAlive(id)) continue;
                visitor(new IEntity(this, id));
            }
        }

        /// <summary>
        /// 按组件编号升序访问指定实体存储中的非空项；值组件以装箱对象传入。
        /// </summary>
        public void ForEachComponent(IEntityId id, Action<int, object> visitor)
        {
            if (!IsAlive(id)) return;
            var store = _components[id.Index];
            if (store == null) return;

            for (int typeId = 0; typeId < store.Length; typeId++)
            {
                var c = store[typeId];
                if (c == null) continue;
                visitor(typeId, c);
            }
        }


        internal void QueryImpl<T1>(int typeId1, Action<IEntity, T1> visitor) where T1 : struct
        {
            if (!_componentIndex.TryGetValue(typeId1, out var set) || set.Count == 0) return;

            var snapshot = _listPool.Get();
            try
            {
                snapshot.AddRange(set);
                foreach (var index in snapshot)
                {
                    if (index < 0 || index >= _alive.Length) continue;
                    if (!_alive[index]) continue;

                    var id = new IEntityId(index, _versions[index]);
                    if (!IsAlive(id)) continue;

                    var store = _components[index];
                    if (store == null || typeId1 >= store.Length) continue;

                    if (store[typeId1] is T1 comp)
                    {
                        visitor(new IEntity(this, id), comp);
                    }
                }
            }
            finally
            {
                _listPool.Release(snapshot);
            }
        }

        internal void QueryImpl<T1, T2>(int typeId1, int typeId2, Action<IEntity, T1, T2> visitor)
            where T1 : struct where T2 : struct
        {
            if (!_componentIndex.TryGetValue(typeId1, out var set) || set.Count == 0) return;

            var snapshot = _listPool.Get();
            try
            {
                snapshot.AddRange(set);
                foreach (var index in snapshot)
                {
                    if (index < 0 || index >= _alive.Length) continue;
                    if (!_alive[index]) continue;

                    var id = new IEntityId(index, _versions[index]);
                    if (!IsAlive(id)) continue;

                    var store = _components[index];
                    if (store == null) continue;
                    if (typeId1 >= store.Length || store[typeId1] == null) continue;
                    if (typeId2 >= store.Length || store[typeId2] == null) continue;

                    if (store[typeId1] is T1 comp1 && store[typeId2] is T2 comp2)
                    {
                        visitor(new IEntity(this, id), comp1, comp2);
                    }
                }
            }
            finally
            {
                _listPool.Release(snapshot);
            }
        }

        internal void QueryImpl<T1, T2, T3>(int typeId1, int typeId2, int typeId3, Action<IEntity, T1, T2, T3> visitor)
            where T1 : struct where T2 : struct where T3 : struct
        {
            if (!_componentIndex.TryGetValue(typeId1, out var set) || set.Count == 0) return;

            var snapshot = _listPool.Get();
            try
            {
                snapshot.AddRange(set);
                foreach (var index in snapshot)
                {
                    if (index < 0 || index >= _alive.Length) continue;
                    if (!_alive[index]) continue;

                    var id = new IEntityId(index, _versions[index]);
                    if (!IsAlive(id)) continue;

                    var store = _components[index];
                    if (store == null) continue;
                    if (typeId1 >= store.Length || store[typeId1] == null) continue;
                    if (typeId2 >= store.Length || store[typeId2] == null) continue;
                    if (typeId3 >= store.Length || store[typeId3] == null) continue;

                    if (store[typeId1] is T1 comp1 && store[typeId2] is T2 comp2 && store[typeId3] is T3 comp3)
                    {
                        visitor(new IEntity(this, id), comp1, comp2, comp3);
                    }
                }
            }
            finally
            {
                _listPool.Release(snapshot);
            }
        }

        #endregion

        #region 父子关系

        /// <summary>
        /// 返回存活父实体的句柄；实体无效或没有存活父级时返回默认句柄。
        /// </summary>
        public IEntity GetParent(IEntityId id)
        {
            if (!TryValidateId(id)) return default(IEntity);
            var parentIndex = _parentIndex[id.Index];
            if (parentIndex < 0) return default(IEntity);
            var parentId = new IEntityId(parentIndex, _versions[parentIndex]);
            return IsAlive(parentId) ? new IEntity(this, parentId) : default(IEntity);
        }

        /// <summary>
        /// 将存活子实体迁移到存活父实体下；已在该父级时不操作，不允许把实体挂到自身。
        /// </summary>
        public void SetParent(IEntityId child, IEntityId parent)
        {
            if (!TryValidateId(child) || !TryValidateId(parent)) return;
            if (child.Index == parent.Index)
                throw new ArgumentException("Entity cannot be parent of itself");

            var oldParentIndex = _parentIndex[child.Index];
            if (oldParentIndex == parent.Index) return;

            /*
             * 从旧父级移除
             */
            if (oldParentIndex >= 0 && _children[oldParentIndex] != null)
            {
                _children[oldParentIndex].Remove(child.Index);
            }

            /*
             * 添加到新父级
             */
            _parentIndex[child.Index] = parent.Index;
            if (_children[parent.Index] == null)
            {
                _children[parent.Index] = _listPool.Get();
            }
            _children[parent.Index].Add(child.Index);

            _events.Publish(new ParentChanged(
                child,
                oldParentIndex >= 0 ? new IEntityId(oldParentIndex, _versions[oldParentIndex]) : default(IEntityId),
                parent
            ));
        }

        /// <summary>
        /// 按逻辑子编号挂接存活实体；同一父级下已登记相同编号时抛出异常，不允许挂到自身。
        /// </summary>
        public void SetParent(IEntityId child, IEntityId parent, int logicalChildId)
        {
            if (!TryValidateId(child) || !TryValidateId(parent)) return;
            if (child.Index == parent.Index)
                throw new ArgumentException("Entity cannot be parent of itself");

            /*
             * 验证逻辑ID不重复
             */
            if (_childIdToIndex[parent.Index] != null && _childIdToIndex[parent.Index].ContainsKey(logicalChildId))
                throw new InvalidOperationException($"Duplicate logicalChildId {logicalChildId} under parent {parent}");

            /*
             * 先从旧父级移除
             */
            var oldParentIndex = _parentIndex[child.Index];
            if (oldParentIndex >= 0 && oldParentIndex != parent.Index)
            {
                RemoveChildLink(oldParentIndex, child.Index);
            }

            _parentIndex[child.Index] = parent.Index;

            if (_children[parent.Index] == null)
            {
                _children[parent.Index] = _listPool.Get();
            }
            if (_childIds[parent.Index] == null)
            {
                _childIds[parent.Index] = _listPool.Get();
            }
            if (_childIdToIndex[parent.Index] == null)
            {
                _childIdToIndex[parent.Index] = new Dictionary<int, int>();
            }

            _children[parent.Index].Add(child.Index);
            _childIds[parent.Index].Add(logicalChildId);
            _childIdToIndex[parent.Index][logicalChildId] = _children[parent.Index].Count - 1;

            _events.Publish(new ParentChanged(
                child,
                oldParentIndex >= 0 ? new IEntityId(oldParentIndex, _versions[oldParentIndex]) : default(IEntityId),
                parent
            ));
        }

        /// <summary>
        /// 返回父级记录中的直接子实体数量；标识无效时返回零。
        /// </summary>
        public int GetChildCount(IEntityId id)
        {
            if (!TryValidateId(id)) return 0;
            return _children[id.Index] != null ? _children[id.Index].Count : 0;
        }

        /// <summary>
        /// 按当前子列表索引取句柄；父标识无效或索引越界时抛出异常。
        /// </summary>
        public IEntity GetChild(IEntityId id, int index)
        {
            if (!TryValidateId(id))
                throw new ArgumentException($"Invalid entity id: {id}");

            var list = _children[id.Index];
            if (list == null || index < 0 || index >= list.Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            var childIndex = list[index];
            var childId = new IEntityId(childIndex, _versions[childIndex]);
            return new IEntity(this, childId);
        }

        /// <summary>
        /// 按挂接时登记的逻辑子编号查找存活子实体；未命中时输出默认句柄。
        /// </summary>
        public bool TryGetChildById(IEntityId parent, int logicalChildId, out IEntity child)
        {
            child = default(IEntity);
            if (!TryValidateId(parent)) return false;

            var map = _childIdToIndex[parent.Index];
            if (map == null || !map.TryGetValue(logicalChildId, out var idx)) return false;

            var list = _children[parent.Index];
            if (list == null || idx < 0 || idx >= list.Count) return false;

            var childIndex = list[idx];
            var childId = new IEntityId(childIndex, _versions[childIndex]);
            if (!IsAlive(childId)) return false;

            child = new IEntity(this, childId);
            return true;
        }

        #endregion

        #region 元数据

        /// <summary>
        /// 读取调试名称；非调试且非编辑器构建或实体失效时返回空引用。
        /// </summary>
        public string GetName(IEntityId id)
        {
#if UNITY_EDITOR || DEBUG
            if (!TryValidateId(id)) return null;
            return _names[id.Index];
#else
            return null;
#endif
        }

        /// <summary>
        /// 在编辑器或调试构建中更新存活实体的名称；其他构建不执行写入。
        /// </summary>
        public void SetName(IEntityId id, string name)
        {
#if UNITY_EDITOR || DEBUG
            if (!TryValidateId(id)) return;
            _names[id.Index] = name;
#endif
        }

        #endregion

        #region 内部方法

        private IEntityId AllocateEntity()
        {
            int index;
            if (!_freeIndices.TryPop(out index))
            {
                if (_nextEntityIndex == _versions.Length)
                {
                    if (_versions.Length >= _maxCapacity)
                        throw new InvalidOperationException($"Entity world capacity exceeded: {_maxCapacity}");
                    var newSize = _versions.Length <= _maxCapacity / 2
                        ? _versions.Length * 2
                        : _maxCapacity;
                    Allocate(newSize);
                }
                index = _nextEntityIndex++;
            }

            var version = _versions[index];
            _alive[index] = true;
            _parentIndex[index] = -1;
            _aliveCount++;

            return new IEntityId(index, version);
        }

        private int Allocate(int newSize)
        {
            var oldSize = _versions.Length;

            Array.Resize(ref _versions, newSize);
            Array.Resize(ref _alive, newSize);
            Array.Resize(ref _parentIndex, newSize);
            Array.Resize(ref _children, newSize);
            Array.Resize(ref _childIds, newSize);
            Array.Resize(ref _childIdToIndex, newSize);
            Array.Resize(ref _components, newSize);

#if UNITY_EDITOR || DEBUG
            Array.Resize(ref _names, newSize);
#endif

            for (int i = oldSize; i < newSize; i++)
            {
                _versions[i] = 1;
                _alive[i] = false;
                _parentIndex[i] = -1;
            }

            return oldSize;
        }

        private bool TryValidateId(IEntityId id)
        {
            if (id.Index < 0 || id.Index >= _versions.Length)
            {
                _logHandler?.Invoke($"EntityWorld: Invalid entity id index: {id.Index}");
                return false;
            }
            if (!_alive[id.Index])
            {
                _logHandler?.Invoke($"EntityWorld: Entity already destroyed: {id}");
                return false;
            }
            if (_versions[id.Index] != id.Version)
            {
                _logHandler?.Invoke($"EntityWorld: Entity version mismatch: {id} (current: {_versions[id.Index]})");
                return false;
            }
            return true;
        }

        private void InternalDestroy(IEntityId id, bool recursive)
        {
            var index = id.Index;

            /*
             * 递归销毁子实体
             */
            if (recursive)
            {
                var childList = _children[index];
                if (childList != null && childList.Count > 0)
                {
                    var snapshot = _listPool.Get();
                    snapshot.AddRange(childList);
                    try
                    {
                        foreach (var childIndex in snapshot)
                        {
                            if (childIndex < 0 || childIndex >= _versions.Length) continue;
                            var childId = new IEntityId(childIndex, _versions[childIndex]);
                            if (IsAlive(childId)) InternalDestroy(childId, recursive: true);
                        }
                    }
                    finally
                    {
                        _listPool.Release(snapshot);
                    }
                }
            }
            else
            {
                /*
                 * 非递归：解除父子关系，但不销毁子实体
                 */
                var childList = _children[index];
                if (childList != null)
                {
                    foreach (var childIndex in childList)
                    {
                        if (childIndex >= 0 && childIndex < _parentIndex.Length)
                            _parentIndex[childIndex] = -1;
                    }
                }
            }

            /*
             * 从父级移除
             */
            var parentIndex = _parentIndex[index];
            if (parentIndex >= 0 && _children[parentIndex] != null)
            {
                _children[parentIndex].Remove(index);
            }

            /*
             * 清理组件
             */
            var store = _components[index];
            if (store != null)
            {
                for (int i = 0; i < store.Length; i++)
                {
                    if (store[i] == null) continue;
                    if (_componentIndex.TryGetValue(i, out var set))
                        set.Remove(index);
                }
                _components[index] = null;
            }

            /*
             * 清理子级列表
             */
            var childListRef = _children[index];
            if (childListRef != null)
            {
                _listPool.Release(childListRef);
                _children[index] = null;
            }

            /*
             * 标记销毁
             */
            _alive[index] = false;
            _versions[index]++;
            _aliveCount--;

            _freeIndices.Push(index);
            _events.Publish(new EntityDestroyed(id));
        }

        private void SetComponentInternal<T>(int entityIndex, int typeId, T component)
        {
            if (entityIndex < 0 || entityIndex >= _components.Length)
            {
                _logHandler?.Invoke($"EntityWorld.SetComponentInternal: entityIndex={entityIndex} out of bounds, _components.Length={_components.Length}");
                return;
            }
            if (typeId < 0)
            {
                _logHandler?.Invoke($"EntityWorld.SetComponentInternal: typeId={typeId} is negative! EntityIndex={entityIndex}");
                return;
            }
            var store = _components[entityIndex];

            /*
             * 延迟分配组件数组
             */
            if (store == null)
            {
                store = new object[8];
                _components[entityIndex] = store;
            }

            /*
             * 确保 store 有足够的容量
             */
            if (typeId >= store.Length)
            {
                var newSize = store.Length * 2;
                while (newSize <= typeId) newSize *= 2;
                Array.Resize(ref store, newSize);
                _components[entityIndex] = store;
            }

            var had = store[typeId] != null;
            store[typeId] = component;

            if (!had)
            {
                if (!_componentIndex.TryGetValue(typeId, out var set))
                {
                    set = new HashSet<int>();
                    _componentIndex[typeId] = set;
                }
                set.Add(entityIndex);
            }

            _events.Publish(new ComponentSet(
                new IEntityId(entityIndex, _versions[entityIndex]),
                typeId,
                component
            ));
        }

        private bool RemoveComponentById(int entityIndex, int typeId)
        {
            var store = _components[entityIndex];
            if (store == null || typeId >= store.Length || store[typeId] == null)
                return false;

            store[typeId] = null;

            if (_componentIndex.TryGetValue(typeId, out var set))
                set.Remove(entityIndex);

            _events.Publish(new ComponentRemoved(
                new IEntityId(entityIndex, _versions[entityIndex]),
                typeId
            ));

            return true;
        }

        private void RemoveChildLink(int parentIndex, int childIndex)
        {
            var list = _children[parentIndex];
            if (list == null) return;

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != childIndex) continue;

                list.RemoveAt(i);

                var ids = _childIds[parentIndex];
                var map = _childIdToIndex[parentIndex];
                if (ids != null && i < ids.Count)
                {
                    var removedChildId = ids[i];
                    ids.RemoveAt(i);
                    if (map != null) map.Remove(removedChildId);

                    if (map != null)
                    {
                        for (int k = i; k < list.Count; k++)
                        {
                            map[ids[k]] = k;
                        }
                    }
                }

                return;
            }
        }

        #endregion
    }
}

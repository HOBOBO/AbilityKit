using System;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 由所属世界引用和带版本标识组成的只读实体句柄。
    /// 默认句柄未绑定世界，操作前应检查存活性；拷贝句柄不会拷贝实体或组件。
    /// </summary>
    public readonly struct IEntity : IEquatable<IEntity>
    {
        private readonly IECWorld _world;
        private readonly IEntityId _id;

        internal IEntity(IECWorld world, IEntityId id)
        {
            _world = world;
            _id = id;
        }

        /// <summary>
        /// 实体唯一标识符。
        /// </summary>
        public IEntityId Id => _id;

        /// <summary>
        /// 所属的世界。
        /// </summary>
        public IECWorld World => _world;

        /// <summary>
        /// 当前世界仍拥有该版本实体时为真；默认句柄和已回收的句柄均无效。
        /// </summary>
        public bool IsValid => _world != null && _world.IsAlive(_id);

        /// <summary>
        /// 实体是否无效（已销毁）。
        /// </summary>
        public bool IsNull => !IsValid;

        #region 组件操作

        /// <summary>
        /// 添加或更新值类型组件（链式调用）。
        /// </summary>
        public IEntity With<T>(T component) where T : struct
        {
            _world.SetComponent(_id, component);
            return this;
        }

        /// <summary>
        /// 添加或更新引用类型组件（链式调用）。
        /// </summary>
        public IEntity WithRef<T>(T component) where T : class
        {
            _world.SetComponentRef(_id, component);
            return this;
        }

        /// <summary>
        /// 按显式类型键设置引用组件；传入空引用可移除该组件，返回当前实体以便链式调用。
        /// </summary>
        public IEntity WithRef(Type componentType, object component)
        {
            _world.SetComponentRef(_id, componentType, component);
            return this;
        }

        /// <summary>
        /// 获取指定值组件；需要容忍缺失时使用 TryGet。
        /// </summary>
        public T Get<T>() where T : struct => _world.GetComponent<T>(_id);

        /// <summary>
        /// 获取引用类型组件。
        /// </summary>
        public T GetRef<T>() where T : class => _world.GetComponentRef<T>(_id);

        /// <summary>
        /// 尝试获取值类型组件。
        /// </summary>
        public bool TryGet<T>(out T component) where T : struct => _world.TryGetComponent(_id, out component);

        /// <summary>
        /// 尝试获取引用类型组件。
        /// </summary>
        public bool TryGetRef<T>(out T component) where T : class => _world.TryGetComponentRef(_id, out component);

        /// <summary>
        /// 查询所属世界是否有实体包含该值组件，不检查当前实体是否持有它。
        /// </summary>
        public bool Has<T>() where T : struct => _world.HasComponent<T>();

        /// <summary>
        /// 移除指定组件。
        /// </summary>
        public bool Remove<T>() where T : struct => _world.RemoveComponent<T>(_id);

        #endregion

        #region 父子关系

        /// <summary>
        /// 设置父实体（链式调用）。
        /// </summary>
        public IEntity SetParent(IEntity parent)
        {
            _world.SetParent(_id, parent._id);
            return this;
        }

        /// <summary>
        /// 设置带逻辑ID的父实体（链式调用）。
        /// </summary>
        public IEntity SetParent(IEntity parent, int logicalChildId)
        {
            _world.SetParent(_id, parent._id, logicalChildId);
            return this;
        }

        /// <summary>
        /// 创建挂在当前实体下的子实体，返回当前实体而不是新建的子实体。
        /// </summary>
        public IEntity AddChild()
        {
            _world.CreateChild(this);
            return this;
        }

        /// <summary>
        /// 按逻辑子编号建立子实体，返回当前实体以便继续链式调用。
        /// </summary>
        public IEntity AddChild(int logicalChildId)
        {
            _world.CreateChild(this, logicalChildId);
            return this;
        }

        /// <summary>
        /// 获取当前父实体句柄；无父时返回默认句柄。
        /// </summary>
        public IEntity Parent => _world.GetParent(_id);

        /// <summary>
        /// 子实体数量。
        /// </summary>
        public int ChildCount => _world.GetChildCount(_id);

        /// <summary>
        /// 获取指定索引的子实体。
        /// </summary>
        public IEntity GetChild(int index) => _world.GetChild(_id, index);

        /// <summary>
        /// 尝试通过逻辑ID获取子实体。
        /// </summary>
        public bool TryGetChildById(int logicalChildId, out IEntity child)
            => _world.TryGetChildById(_id, logicalChildId, out child);

        #endregion

        #region 生命周期

        /// <summary>
        /// 请求非递归销毁当前实体，其直接子实体保留。
        /// </summary>
        public void Destroy()
        {
            _world.Destroy(_id);
        }

        #endregion

        #region 元数据

        /// <summary>
        /// 获取名称。
        /// </summary>
        public string Name => _world.GetName(_id);

        /// <summary>
        /// 设置名称。
        /// </summary>
        public void SetName(string name)
        {
            _world.SetName(_id, name);
        }

        #endregion

        #region IEquatable

        /// <summary>
        /// 比较世界引用和带版本的标识，不要求实体仍存活。
        /// </summary>
        public bool Equals(IEntity other)
        {
            return ReferenceEquals(_world, other._world) && _id.Equals(other._id);
        }

        /// <summary>
        /// 当对象为同一世界的同一版本实体句柄时返回真。
        /// </summary>
        public override bool Equals(object obj) => obj is IEntity other && Equals(other);

        /// <summary>
        /// 结合世界引用和实体标识计算哈希，不依赖实体当前是否存活。
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                return ((_world != null ? _world.GetHashCode() : 0) * 397) ^ _id.GetHashCode();
            }
        }

        /// <summary>
        /// 判断两个句柄是否引用同一世界的同一版本实体。
        /// </summary>
        public static bool operator ==(IEntity left, IEntity right) => left.Equals(right);

        /// <summary>
        /// 判断两个句柄的世界引用或带版本标识是否不同。
        /// </summary>
        public static bool operator !=(IEntity left, IEntity right) => !left.Equals(right);

        #endregion

        /// <summary>
        /// 生成包含标识、有效性或调试名称的字符串，不用作持久化标识。
        /// </summary>
        public override string ToString()
        {
            if (_world == null) return "Entity(null)";
            if (!IsValid) return $"Entity({_id}) [Invalid]";
            var name = _world.GetName(_id);
            return string.IsNullOrEmpty(name)
                ? $"Entity({_id})"
                : $"Entity({_id}) [{name}]";
        }
    }
}

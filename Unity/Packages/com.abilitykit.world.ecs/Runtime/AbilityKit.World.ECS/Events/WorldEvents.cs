using System;

namespace AbilityKit.World.ECS
{
    #region 生命周期事件

    /// <summary>
    /// 实体创建事件。
    /// </summary>
    public struct EntityCreated
    {
        /// <summary>
        /// 新建实体的带版本标识。
        /// </summary>
        public IEntityId EntityId;
        /// <summary>
        /// 新建实体的句柄，可用来访问所属世界。
        /// </summary>
        public IEntity Entity;
        /// <summary>
        /// 创建时附带的调试名称，未提供时为空引用。
        /// </summary>
        public string Name;

        /// <summary>
        /// 保存实体标识、句柄和创建时传入的名称，不重新读取世界。
        /// </summary>
        public EntityCreated(IEntityId entityId, IEntity entity, string name)
        {
            EntityId = entityId;
            Entity = entity;
            Name = name;
        }

        /// <summary>
        /// 仅按实体标识判断两个创建事件是否相等。
        /// </summary>
        public bool Equals(EntityCreated other) => EntityId.Equals(other.EntityId);
        /// <summary>
        /// 判断对象是否为实体标识相同的创建事件。
        /// </summary>
        public override bool Equals(object obj) => obj is EntityCreated other && Equals(other);
        /// <summary>
        /// 按实体标识计算哈希，不使用名称或实体句柄。
        /// </summary>
        public override int GetHashCode() => EntityId.GetHashCode();
    }

    /// <summary>
    /// 实体销毁事件。
    /// </summary>
    public struct EntityDestroyed
    {
        /// <summary>
        /// 已销毁实体在槽位回收前的标识。
        /// </summary>
        public IEntityId EntityId;

        /// <summary>
        /// 用销毁前的实体标识构造事件，不保留实体句柄。
        /// </summary>
        public EntityDestroyed(IEntityId entityId)
        {
            EntityId = entityId;
        }

        /// <summary>
        /// 仅按被销毁的实体标识判断相等。
        /// </summary>
        public bool Equals(EntityDestroyed other) => EntityId.Equals(other.EntityId);
        /// <summary>
        /// 判断对象是否为实体标识相同的销毁事件。
        /// </summary>
        public override bool Equals(object obj) => obj is EntityDestroyed other && Equals(other);
        /// <summary>
        /// 使用已销毁实体标识计算哈希。
        /// </summary>
        public override int GetHashCode() => EntityId.GetHashCode();
    }

    #endregion

    #region 组件事件

    /// <summary>
    /// 组件设置事件。
    /// </summary>
    public struct ComponentSet
    {
        /// <summary>
        /// 组件写入目标的实体标识。
        /// </summary>
        public IEntityId EntityId;
        /// <summary>
        /// 当前组件注册表中的类型编号。
        /// </summary>
        public int ComponentTypeId;
        /// <summary>
        /// 写入的组件内容；值组件装箱，引用组件不复制。
        /// </summary>
        public object Component;

        /// <summary>
        /// 将本次写入的实体、类型编号和组件值打包为事件。
        /// </summary>
        public ComponentSet(IEntityId entityId, int componentTypeId, object component)
        {
            EntityId = entityId;
            ComponentTypeId = componentTypeId;
            Component = component;
        }

        /// <summary>
        /// 按实体标识和类型编号比较，不比较组件内容。
        /// </summary>
        public bool Equals(ComponentSet other) => EntityId.Equals(other.EntityId) && ComponentTypeId == other.ComponentTypeId;
        /// <summary>
        /// 判断对象是否为实体和组件类型均匹配的设置事件。
        /// </summary>
        public override bool Equals(object obj) => obj is ComponentSet other && Equals(other);
        /// <summary>
        /// 根据实体标识和组件类型编号计算哈希。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(EntityId, ComponentTypeId);
    }

    /// <summary>
    /// 组件移除事件。
    /// </summary>
    public struct ComponentRemoved
    {
        /// <summary>
        /// 被移除组件原来所属的实体标识。
        /// </summary>
        public IEntityId EntityId;
        /// <summary>
        /// 被移除组件在当前注册表中的类型编号。
        /// </summary>
        public int ComponentTypeId;

        /// <summary>
        /// 保存移除发生的实体和组件类型，不保存被移除的值。
        /// </summary>
        public ComponentRemoved(IEntityId entityId, int componentTypeId)
        {
            EntityId = entityId;
            ComponentTypeId = componentTypeId;
        }

        /// <summary>
        /// 按实体标识和组件类型编号判断相等。
        /// </summary>
        public bool Equals(ComponentRemoved other) => EntityId.Equals(other.EntityId) && ComponentTypeId == other.ComponentTypeId;
        /// <summary>
        /// 判断对象是否为实体和组件类型均匹配的移除事件。
        /// </summary>
        public override bool Equals(object obj) => obj is ComponentRemoved other && Equals(other);
        /// <summary>
        /// 根据实体标识与被移除的组件类型编号计算哈希。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(EntityId, ComponentTypeId);
    }

    #endregion

    #region 层级事件

    /// <summary>
    /// 父子关系变化事件。
    /// </summary>
    public struct ParentChanged
    {
        /// <summary>
        /// 父级发生变化的子实体标识。
        /// </summary>
        public IEntityId ChildId;
        /// <summary>
        /// 旧父实体标识；是否有旧父级由 HasOldParent 表示。
        /// </summary>
        public IEntityId OldParentId;
        /// <summary>
        /// 本次挂接的新父实体标识。
        /// </summary>
        public IEntityId NewParentId;
        /// <summary>
        /// 表示构造事件时是否传入旧父级，不验证旧父级存活状态。
        /// </summary>
        public bool HasOldParent;

        /// <summary>
        /// 构造没有旧父级的挂接事件，旧父标识为默认值。
        /// </summary>
        public ParentChanged(IEntityId childId, IEntityId newParentId)
        {
            ChildId = childId;
            OldParentId = default(IEntityId);
            NewParentId = newParentId;
            HasOldParent = false;
        }

        /// <summary>
        /// 构造包含旧父级和新父级的事件，不校验标识的有效性。
        /// </summary>
        public ParentChanged(IEntityId childId, IEntityId oldParentId, IEntityId newParentId)
        {
            ChildId = childId;
            OldParentId = oldParentId;
            NewParentId = newParentId;
            HasOldParent = true;
        }

        /// <summary>
        /// 只按子实体标识判断两次变更是否相等。
        /// </summary>
        public bool Equals(ParentChanged other) => ChildId.Equals(other.ChildId);
        /// <summary>
        /// 判断对象是否为子实体标识相同的父级变更事件。
        /// </summary>
        public override bool Equals(object obj) => obj is ParentChanged other && Equals(other);
        /// <summary>
        /// 依据子实体标识计算哈希，不使用新旧父标识。
        /// </summary>
        public override int GetHashCode() => ChildId.GetHashCode();
    }

    #endregion
}

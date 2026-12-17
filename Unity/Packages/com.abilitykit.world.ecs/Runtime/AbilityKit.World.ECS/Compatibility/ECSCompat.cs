using System;
using System.Collections.Generic;
using AbilityKit.World.ECS;

namespace AbilityKit.Ability.Share.ECS
{
    /// <summary>
    /// [兼容性别名] 请使用 <see cref="AbilityKit.World.ECS.IEntityId"/> 代替。
    /// </summary>
    [System.Obsolete("Use AbilityKit.World.ECS.IEntityId instead.")]
    public readonly struct IEntityId
    {
        /// <summary>
        /// 旧版角色编号，不带世界或槽位版本。
        /// </summary>
        public readonly int ActorId;

        /// <summary>
        /// 保存旧版整数角色编号，不校验是否存在对应实体。
        /// </summary>
        public IEntityId(int actorId)
        {
            ActorId = actorId;
        }

        /// <summary>
        /// 旧版标识只将正角色编号视为有效，不检查世界中的存活性。
        /// </summary>
        public bool IsValid => ActorId > 0;

        /// <summary>
        /// 将角色编号转为诊断字符串。
        /// </summary>
        public override string ToString() => ActorId.ToString();

        /// <summary>
        /// 将角色编号用作新版槽位索引并将版本设为零；不解析存活实体。
        /// </summary>
        public static explicit operator global::AbilityKit.World.ECS.IEntityId(IEntityId id) =>
            new global::AbilityKit.World.ECS.IEntityId(id.ActorId, 0);
    }

    /// <summary>
    /// [兼容性别名] 请使用 <see cref="AbilityKit.World.ECS.IEntityId"/> 代替。
    /// </summary>
    [System.Obsolete("Use AbilityKit.World.ECS.IEntityId instead.")]
    public readonly struct EcsEntityId
    {
        /// <summary>
        /// 保存旧接口中的整数角色编号。
        /// </summary>
        public readonly int ActorId;

        /// <summary>
        /// 直接保存角色编号，不检查是否对应现有实体。
        /// </summary>
        public EcsEntityId(int actorId) => ActorId = actorId;
        /// <summary>
        /// 将字符串解析为整数编号；格式错误或超出整数范围时抛出异常。
        /// </summary>
        public EcsEntityId(string actorId) => ActorId = int.Parse(actorId);
        /// <summary>
        /// 只排除编号零，负编号也满足此旧接口的有效性检查。
        /// </summary>
        public bool IsValid => ActorId != 0;
        /// <summary>
        /// 返回角色编号的文本表示。
        /// </summary>
        public override string ToString() => ActorId.ToString();
    }

    /// <summary>
    /// [兼容性别名] 请使用 <see cref="AbilityKit.World.ECS.IEntity"/> 代替。
    /// </summary>
    [System.Obsolete("Use AbilityKit.World.ECS.IEntity instead.")]
    public readonly struct IEntity
    {
        /// <summary>
        /// 保存角色标识，不持有世界引用。
        /// </summary>
        public readonly IEntityId Id;
        /// <summary>
        /// 从旧标识构造兼容句柄，不查询世界。
        /// </summary>
        public IEntity(IEntityId id) => Id = id;
        /// <summary>
        /// 只检查旧版角色标识是否有效，不检查实体存活性。
        /// </summary>
        public bool IsValid => Id.IsValid;
        /// <summary>
        /// 返回旧版角色标识的文本表示。
        /// </summary>
        public override string ToString() => Id.ToString();
    }

    /// <summary>
    /// [兼容性别名] ComponentTypeId 功能已移除。
    /// </summary>
    [System.Obsolete("ComponentTypeId is deprecated.")]
    public static class ComponentTypeId
    {
        /// <summary>
        /// 兼容占位入口，始终返回零；新代码应通过 IComponentRegistry 获取编号。
        /// </summary>
        public static int GetId<T>() where T : struct => 0;
    }
}

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// [兼容性别名] 请使用 <see cref="AbilityKit.World.ECS.IEntity"/> 代替。
    /// </summary>
    [System.Obsolete("Use AbilityKit.World.ECS.IEntity instead.")]
    public readonly struct Entity
    {
        /// <summary>
        /// 保存新版槽位索引和版本组成的标识。
        /// </summary>
        public readonly global::AbilityKit.World.ECS.IEntityId Id;
        /// <summary>
        /// 保存供兼容方法访问实体的所属世界。
        /// </summary>
        public readonly IECWorld World;

        /// <summary>
        /// 保存标识和世界引用；此时不验证标识是否存活。
        /// </summary>
        public Entity(global::AbilityKit.World.ECS.IEntityId id, IECWorld world)
        {
            Id = id;
            World = world;
        }

        /// <summary>
        /// 从新版实体句柄复制标识及世界引用，不复制实体数据。
        /// </summary>
        public Entity(global::AbilityKit.World.ECS.IEntity entity)
        {
            Id = entity.Id;
            World = entity.World;
        }

        /// <summary>
        /// 世界存在且该版本实体在其中存活时为真。
        /// </summary>
        public bool IsValid => World != null && World.IsAlive(Id);
        /// <summary>
        /// 仅输出实体标识，不读取世界状态。
        /// </summary>
        public override string ToString() => Id.ToString();
    }

    /// <summary>
    /// [兼容性别名] 请使用 <see cref="AbilityKit.World.ECS.IECWorld"/> 代替。
    /// </summary>
    [System.Obsolete("Use AbilityKit.World.ECS.IECWorld instead.")]
    public interface IEntityWorld : IECWorld { }

    /// <summary>
    /// 适配旧 Entity 句柄的操作；新代码应优先使用 IEntity 的实例方法。
    /// </summary>
    public static class EntityExtensions
    {
        /// <summary>
        /// 尝试通过绑定的世界读取引用组件；没有世界时返回假。
        /// </summary>
        public static bool TryGetComponent<T>(this Entity entity, out T component) where T : class
        {
            component = default(T);
            if (entity.World == null) return false;
            return entity.World.TryGetComponentRef(entity.Id, out component);
        }

        /// <summary>
        /// 尝试按泛型类型读取引用组件，与旧版 TryGetComponent 行为相同。
        /// </summary>
        public static bool TryGetRef<T>(this Entity entity, out T component) where T : class
        {
            component = default(T);
            if (entity.World == null) return false;
            return entity.World.TryGetComponentRef(entity.Id, out component);
        }

        /// <summary>
        /// 读取引用组件；没有世界或组件不存在时返回空引用。
        /// </summary>
        public static T GetComponent<T>(this Entity entity) where T : class
        {
            if (entity.World == null) return default;
            return entity.World.GetComponentRef<T>(entity.Id);
        }

        /// <summary>
        /// 通过绑定的世界设置或移除引用组件，返回原句柄。
        /// </summary>
        public static Entity WithRef<T>(this Entity entity, T component) where T : class
        {
            if (entity.World != null)
                entity.World.SetComponentRef(entity.Id, component);
            return entity;
        }

        /// <summary>
        /// 通过绑定的世界设置值组件，返回原句柄。
        /// </summary>
        public static Entity With<T>(this Entity entity, T component) where T : struct
        {
            if (entity.World != null)
                entity.World.SetComponent(entity.Id, component);
            return entity;
        }

        /// <summary>
        /// 以当前实体为父级创建子实体并返回子句柄；未绑定世界时返回默认句柄。
        /// </summary>
        public static Entity AddChild(this Entity entity)
        {
            if (entity.World == null) return default;
            var parentEntity = entity.World.Wrap(entity.Id);
            var child = entity.World.CreateChild(parentEntity);
            return new Entity(child.Id, entity.World);
        }

        /// <summary>
        /// 创建带调试名称的子实体并返回子句柄；未绑定世界时返回默认句柄。
        /// </summary>
        public static Entity AddChild(this Entity entity, string debugName)
        {
            if (entity.World == null) return default;
            var child = entity.World.Create(debugName);
            var parentEntity = entity.World.Wrap(entity.Id);
            child.SetParent(parentEntity);
            return new Entity(child.Id, entity.World);
        }

        /// <summary>
        /// 在父实体下按逻辑编号创建子实体并返回子句柄。
        /// </summary>
        public static Entity AddChild(this Entity entity, int childId)
        {
            if (entity.World == null) return default;
            var parentEntity = entity.World.Wrap(entity.Id);
            var child = entity.World.CreateChild(parentEntity, childId);
            return new Entity(child.Id, entity.World);
        }

        /// <summary>
        /// 创建带调试名称的实体，再设置父级和逻辑子编号；返回新子实体的句柄。
        /// </summary>
        public static Entity AddChild(this Entity entity, int childId, string debugName)
        {
            if (entity.World == null) return default;
            var child = entity.World.Create(debugName);
            var parentEntity = entity.World.Wrap(entity.Id);
            child.SetParent(parentEntity, childId);
            return new Entity(child.Id, entity.World);
        }

        /// <summary>
        /// 按逻辑编号查找并包装子句柄；需明确判断是否命中时使用 TryGetChildById。
        /// </summary>
        public static Entity GetChildById(this Entity entity, int id)
        {
            if (entity.World == null) return default;
            entity.World.TryGetChildById(entity.Id, id, out var child);
            return new Entity(child.Id, entity.World);
        }

        /// <summary>
        /// 尝试按逻辑编号查找子实体，失败时输出默认句柄。
        /// </summary>
        public static bool TryGetChildById(this Entity entity, int id, out Entity child)
        {
            child = default;
            if (entity.World == null) return false;
            if (entity.World.TryGetChildById(entity.Id, id, out var c))
            {
                child = new Entity(c.Id, entity.World);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 请求移除指定值组件，返回原句柄而非移除结果。
        /// </summary>
        public static Entity RemoveComponent<T>(this Entity entity) where T : struct
        {
            if (entity.World != null)
                entity.World.RemoveComponent<T>(entity.Id);
            return entity;
        }

        /// <summary>
        /// 返回当前直接子实体数；没有世界时返回零。
        /// </summary>
        public static int ChildCount(this Entity entity)
        {
            if (entity.World == null) return 0;
            return entity.World.GetChildCount(entity.Id);
        }

        /// <summary>
        /// 按当前子列表位置获取子实体；未绑定世界时返回默认句柄。
        /// </summary>
        public static Entity GetChild(this Entity entity, int index)
        {
            if (entity.World == null) return default;
            var child = entity.World.GetChild(entity.Id, index);
            return new Entity(child.Id, entity.World);
        }

        /// <summary>
        /// 请求所属世界非递归销毁该实体；未绑定世界时不操作。
        /// </summary>
        public static void Destroy(this Entity entity)
        {
            if (entity.World != null)
                entity.World.Destroy(entity.Id);
        }
    }

    /// <summary>
    /// 为新版实体句柄保留旧式调用入口；优先使用同名实例方法及所属世界接口。
    /// </summary>
    public static class IEntityExtensions
    {
        /// <summary>
        /// 尝试读取绑定世界中的引用组件，未绑定世界时返回假。
        /// </summary>
        public static bool TryGetComponent<T>(this IEntity entity, out T component) where T : class
        {
            component = default(T);
            if (entity.World != null)
                return entity.World.TryGetComponentRef(entity.Id, out component);
            return false;
        }

        /// <summary>
        /// 转调兼容的引用组件读取入口，失败时输出空引用。
        /// </summary>
        public static bool TryGetRef<T>(this IEntity entity, out T component) where T : class
        {
            return TryGetComponent(entity, out component);
        }

        /// <summary>
        /// 读取引用组件；未绑定世界时返回空引用。
        /// </summary>
        public static T GetComponent<T>(this IEntity entity) where T : class
        {
            if (entity.World != null)
                return entity.World.GetComponentRef<T>(entity.Id);
            return default(T);
        }

        /// <summary>
        /// 转调兼容入口读取引用组件，不返回组件的副本。
        /// </summary>
        public static T GetRef<T>(this IEntity entity) where T : class
        {
            return GetComponent<T>(entity);
        }

        /// <summary>
        /// 通过世界设置或移除引用组件；返回原句柄用于链式调用。
        /// </summary>
        public static IEntity WithRef<T>(this IEntity entity, T component) where T : class
        {
            if (entity.World != null)
                entity.World.SetComponentRef(entity.Id, component);
            return entity;
        }

        /// <summary>
        /// 通过世界设置值组件；返回原句柄用于链式调用。
        /// </summary>
        public static IEntity With<T>(this IEntity entity, T component) where T : struct
        {
            if (entity.World != null)
                entity.World.SetComponent(entity.Id, component);
            return entity;
        }

        /// <summary>
        /// 通过所属世界创建并返回新子实体，不同于返回父句柄的同名实例方法。
        /// </summary>
        public static IEntity AddChild(this IEntity entity)
        {
            if (entity.World == null) return default;
            var parentEntity = entity.World.Wrap(entity.Id);
            var child = entity.World.CreateChild(parentEntity);
            return child;
        }

        /// <summary>
        /// 创建带调试名称的实体并挂到当前父级；返回新子实体。
        /// </summary>
        public static IEntity AddChild(this IEntity entity, string debugName)
        {
            if (entity.World == null) return default;
            var parentEntity = entity.World.Wrap(entity.Id);
            var child = entity.World.Create(debugName);
            child.SetParent(parentEntity);
            return child;
        }

        /// <summary>
        /// 按逻辑子编号创建并返回新子实体，未绑定世界时返回默认句柄。
        /// </summary>
        public static IEntity AddChild(this IEntity entity, int childId)
        {
            if (entity.World == null) return default;
            var parentEntity = entity.World.Wrap(entity.Id);
            var child = entity.World.CreateChild(parentEntity, childId);
            return child;
        }

        /// <summary>
        /// 创建带调试名称的实体并登记父级下的逻辑编号，返回新子实体。
        /// </summary>
        public static IEntity AddChild(this IEntity entity, int childId, string debugName)
        {
            if (entity.World == null) return default;
            var parentEntity = entity.World.Wrap(entity.Id);
            var child = entity.World.Create(debugName);
            child.SetParent(parentEntity, childId);
            return child;
        }

        /// <summary>
        /// 按逻辑编号取得子实体；未绑定世界或未命中时返回默认句柄。
        /// </summary>
        public static IEntity GetChildById(this IEntity entity, int id)
        {
            if (entity.World == null) return default;
            entity.World.TryGetChildById(entity.Id, id, out var child);
            return child;
        }

        /// <summary>
        /// 通过世界按逻辑编号查找子实体；未绑定世界时返回假。
        /// </summary>
        public static bool TryGetChildById(this IEntity entity, int id, out IEntity child)
        {
            if (entity.World == null)
            {
                child = default;
                return false;
            }
            return entity.World.TryGetChildById(entity.Id, id, out child);
        }

        /// <summary>
        /// 尝试获取存活父实体；没有存活父级时返回假。
        /// </summary>
        public static bool TryGetParent(this IEntity entity, out IEntity parent)
        {
            if (entity.World == null)
            {
                parent = default;
                return false;
            }
            parent = entity.World.GetParent(entity.Id);
            return parent.IsValid;
        }

        /// <summary>
        /// 请求移除指定值组件，不返回移除结果。
        /// </summary>
        public static void RemoveComponent<T>(this IEntity entity) where T : struct
        {
            if (entity.World != null)
                entity.World.RemoveComponent<T>(entity.Id);
        }

        /// <summary>
        /// 按类型键移除组件；世界或类型为空引用时不操作。
        /// </summary>
        public static void RemoveComponent(this IEntity entity, Type componentType)
        {
            if (entity.World != null && componentType != null)
            {
                entity.World.RemoveComponent(entity.Id, componentType);
            }
        }

        /// <summary>
        /// 获取直接子实体数，未绑定世界时返回零。
        /// </summary>
        public static int ChildCount(this IEntity entity)
        {
            if (entity.World == null) return 0;
            return entity.World.GetChildCount(entity.Id);
        }

        /// <summary>
        /// 按子列表位置获取子实体；未绑定世界时返回默认句柄。
        /// </summary>
        public static IEntity GetChild(this IEntity entity, int index)
        {
            if (entity.World == null) return default;
            return entity.World.GetChild(entity.Id, index);
        }

        /// <summary>
        /// 请求所属世界非递归销毁实体；未绑定世界时不操作。
        /// </summary>
        public static void Destroy(this IEntity entity)
        {
            if (entity.World != null)
                entity.World.Destroy(entity.Id);
        }
    }

    /// <summary>
    /// 为旧世界调用点提供空引用兜底和事件订阅转发；新代码可直接使用 IECWorld。
    /// </summary>
    public static class IECWorldExtensions
    {
        /// <summary>
        /// 尝试读取调试名称，仅当名称非空且非空字符串时返回真。
        /// </summary>
        public static bool TryGetName(this IECWorld world, global::AbilityKit.World.ECS.IEntityId id, out string name)
        {
            name = world?.GetName(id);
            return !string.IsNullOrEmpty(name);
        }

        /// <summary>
        /// 订阅实体创建事件；没有世界时返回空操作令牌。
        /// </summary>
        public static IDisposable EntityCreated(this IECWorld world, Action<EntityCreated> handler)
        {
            return world?.Events.OnEntityCreated(handler) ?? EmptyDisposable.Instance;
        }

        /// <summary>
        /// 订阅实体销毁事件；没有世界时返回空操作令牌。
        /// </summary>
        public static IDisposable EntityDestroyed(this IECWorld world, Action<EntityDestroyed> handler)
        {
            return world?.Events.OnEntityDestroyed(handler) ?? EmptyDisposable.Instance;
        }

        /// <summary>
        /// 订阅父级变更事件；没有世界时返回空操作令牌。
        /// </summary>
        public static IDisposable ParentChanged(this IECWorld world, Action<ParentChanged> handler)
        {
            return world?.Events.OnParentChanged(handler) ?? EmptyDisposable.Instance;
        }

        /// <summary>
        /// 订阅组件设置事件；没有世界时返回空操作令牌。
        /// </summary>
        public static IDisposable ComponentSet(this IECWorld world, Action<ComponentSet> handler)
        {
            return world?.Events.OnComponentSet(handler) ?? EmptyDisposable.Instance;
        }

        /// <summary>
        /// 订阅组件移除事件；没有世界时返回空操作令牌。
        /// </summary>
        public static IDisposable ComponentRemoved(this IECWorld world, Action<ComponentRemoved> handler)
        {
            return world?.Events.OnComponentRemoved(handler) ?? EmptyDisposable.Instance;
        }

        /// <summary>
        /// 按逻辑编号查找子实体；世界为空时返回假并输出默认句柄。
        /// </summary>
        public static bool TryGetChildById(this IECWorld world, IEntityId parent, int childId, out IEntity child)
        {
            child = default;
            if (world == null) return false;
            return world.TryGetChildById(parent, childId, out child);
        }

        /// <summary>
        /// 转调世界入口创建带调试名称的实体；世界为空时返回默认句柄。
        /// </summary>
        public static IEntity Create(this IECWorld world, string name)
        {
            return world?.Create(name) ?? default;
        }

        /// <summary>
        /// 转调世界入口创建并返回子实体；世界为空时返回默认句柄。
        /// </summary>
        public static IEntity CreateChild(this IECWorld world, IEntity parent)
        {
            if (world == null) return default;
            return world.CreateChild(parent);
        }

        /// <summary>
        /// 转调世界入口按逻辑编号创建子实体；世界为空时返回默认句柄。
        /// </summary>
        public static IEntity CreateChild(this IECWorld world, IEntity parent, int logicalChildId)
        {
            if (world == null) return default;
            return world.CreateChild(parent, logicalChildId);
        }

        /// <summary>
        /// 验证父子关系后查找子实体的当前列表位置；返回的是位置而非注册时的逻辑编号。
        /// </summary>
        public static bool TryGetChildId(this IECWorld world, IEntityId parent, IEntityId child, out int childId)
        {
            childId = 0;
            if (world == null) return false;
            var actualParent = world.GetParent(child);
            if (actualParent.IsValid && actualParent.Id == parent)
            {
                var count = world.GetChildCount(parent);
                for (int i = 0; i < count; i++)
                {
                    var c = world.GetChild(parent, i);
                    if (c.IsValid && c.Id == child)
                    {
                        childId = i;
                        return true;
                    }
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 空的可释放对象。
    /// </summary>
    public sealed class EmptyDisposable : IDisposable
    {
        /// <summary>
        /// 为空操作订阅提供可共享的令牌实例。
        /// </summary>
        public static readonly EmptyDisposable Instance = new EmptyDisposable();
        private EmptyDisposable() { }
        /// <summary>
        /// 不执行操作，可重复调用。
        /// </summary>
        public void Dispose() { }
    }
}

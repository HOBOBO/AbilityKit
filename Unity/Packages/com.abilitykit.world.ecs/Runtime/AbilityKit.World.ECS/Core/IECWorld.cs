using System;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 定义实体创建、组件访问、查询和层级关系的世界级入口。
    /// 标识只在所属世界内有意义，不能用其他世界的同值标识访问实体。
    /// </summary>
    public interface IECWorld
    {

        /// <summary>
        /// 创建空实体。
        /// </summary>
        IEntity Create();

        /// <summary>
        /// 创建带名称的实体（用于调试）。
        /// </summary>
        IEntity Create(string name);

        /// <summary>
        /// 创建子实体。
        /// </summary>
        IEntity CreateChild(IEntity parent);

        /// <summary>
        /// 创建带逻辑ID的子实体。
        /// </summary>
        IEntity CreateChild(IEntity parent, int logicalChildId);

        /// <summary>
        /// 销毁实体（不递归）。
        /// </summary>
        void Destroy(IEntityId id);

        /// <summary>
        /// 递归销毁实体及其所有子实体。
        /// </summary>
        void DestroyRecursive(IEntityId id);

        /// <summary>
        /// 检查实体是否存活。
        /// </summary>
        bool IsAlive(IEntityId id);

        /// <summary>
        /// 将ID包装为实体句柄。
        /// </summary>
        IEntity Wrap(IEntityId id);

        /// <summary>
        /// 设置值类型组件。
        /// </summary>
        void SetComponent<T>(IEntityId id, T component) where T : struct;

        /// <summary>
        /// 设置引用类型组件（null表示移除）。
        /// </summary>
        void SetComponentRef<T>(IEntityId id, T component) where T : class;

        /// <summary>
        /// 为显式指定的引用组件类型设置实例；空引用用于移除该类型的组件。
        /// </summary>
        void SetComponentRef(IEntityId id, Type componentType, object component);

        /// <summary>
        /// 获取指定实体的值组件；需要容忍缺失时应使用 TryGetComponent。
        /// </summary>
        T GetComponent<T>(IEntityId id) where T : struct;

        /// <summary>
        /// 获取引用类型组件（未找到时返回null）。
        /// </summary>
        T GetComponentRef<T>(IEntityId id) where T : class;

        /// <summary>
        /// 尝试获取值类型组件。
        /// </summary>
        bool TryGetComponent<T>(IEntityId id, out T component) where T : struct;

        /// <summary>
        /// 尝试获取引用类型组件。
        /// </summary>
        bool TryGetComponentRef<T>(IEntityId id, out T component) where T : class;

        /// <summary>
        /// 检查世界中是否存在拥有指定值组件的存活实体，而非查询某个实体。
        /// </summary>
        bool HasComponent<T>() where T : struct;

        /// <summary>
        /// 移除组件。
        /// </summary>
        bool RemoveComponent<T>(IEntityId id) where T : struct;

        /// <summary>
        /// 按运行时类型移除组件，返回是否确实移除了已有组件。
        /// </summary>
        bool RemoveComponent(IEntityId id, Type componentType);

        /// <summary>
        /// 查询拥有指定组件类型的所有存活实体。
        /// </summary>
        EntityQuery<T> Query<T>() where T : struct;

        /// <summary>
        /// 查询拥有两个指定组件类型的实体。
        /// </summary>
        EntityQuery<T1, T2> Query<T1, T2>() where T1 : struct where T2 : struct;

        /// <summary>
        /// 查询拥有三个指定组件类型的实体。
        /// </summary>
        EntityQuery<T1, T2, T3> Query<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct;

        /// <summary>
        /// 遍历所有存活实体。
        /// </summary>
        void ForEachAlive(Action<IEntity> visitor);

        /// <summary>
        /// 遍历实体的所有组件（用于调试/编辑器）。
        /// </summary>
        void ForEachComponent(IEntityId id, Action<int, object> visitor);

        /// <summary>
        /// 获取父实体句柄；无父时返回默认句柄。
        /// </summary>
        IEntity GetParent(IEntityId id);

        /// <summary>
        /// 设置父实体。
        /// </summary>
        void SetParent(IEntityId child, IEntityId parent);

        /// <summary>
        /// 设置带逻辑ID的父子关系。
        /// </summary>
        void SetParent(IEntityId child, IEntityId parent, int logicalChildId);

        /// <summary>
        /// 获取子实体数量。
        /// </summary>
        int GetChildCount(IEntityId id);

        /// <summary>
        /// 获取指定索引的子实体。
        /// </summary>
        IEntity GetChild(IEntityId id, int index);

        /// <summary>
        /// 尝试通过逻辑ID获取子实体。
        /// </summary>
        bool TryGetChildById(IEntityId parent, int logicalChildId, out IEntity child);

        /// <summary>
        /// 获取实体名称（调试用）。
        /// </summary>
        string GetName(IEntityId id);

        /// <summary>
        /// 设置实体名称（调试用）。
        /// </summary>
        void SetName(IEntityId id, string name);

        /// <summary>
        /// 当前存活实体数量。
        /// </summary>
        int AliveCount { get; }

        /// <summary>
        /// 已分配实体槽位总数（含已销毁）。
        /// </summary>
        int TotalCapacity { get; }

        /// <summary>
        /// 事件总线。
        /// </summary>
        IWorldEventBus Events { get; }
    }
}

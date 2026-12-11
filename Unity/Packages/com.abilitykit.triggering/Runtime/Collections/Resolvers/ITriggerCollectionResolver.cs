using System;

namespace AbilityKit.Triggering.Collections
{
    /// <summary>
    /// 在当前执行环境将集合句柄解析为只读元素序列。
    /// </summary>
    public interface ITriggerCollectionResolver
    {
        /// <summary>
        /// 查询本存储已登记的有效句柄，不创建集合；不可解析时返回 false。
        /// </summary>
        bool TryResolve(TriggerCollectionHandle handle, out IReadOnlyTriggerCollection collection);
    }

    /// <summary>
    /// 在只读解析外增加登记和释放；调用方管理登记范围。
    /// </summary>
    public interface IMutableTriggerCollectionResolver : ITriggerCollectionResolver
    {
        /// <summary>
        /// 登记集合引用并返回当前存储分配的句柄，不复制元素。
        /// </summary>
        TriggerCollectionHandle Register(IReadOnlyTriggerCollection collection);
        /// <summary>
        /// 移除句柄映射，不释放外部持有的集合；不存在时返回 false。
        /// </summary>
        bool Release(TriggerCollectionHandle handle);
    }

    /// <summary>
    /// 可清空和释放的集合句柄存储，由装配它的执行会话管理。
    /// </summary>
    public interface ITriggerCollectionStore : IMutableTriggerCollectionResolver, IDisposable
    {
        /// <summary>
        /// 当前仍有登记的句柄数。
        /// </summary>
        int Count { get; }
        /// <summary>
        /// 撤销所有句柄映射，不重置句柄分配顺序。
        /// </summary>
        void Clear();
    }
}

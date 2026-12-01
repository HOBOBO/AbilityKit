#nullable enable
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 按分类键查询实体 ID 的索引契约。
    /// </summary>
    public interface IKeyedEntityIndex<TKey, TId> : IEntityIndex<TId>
    {
        /// <summary>
        /// 返回指定键的实体 ID 集合；缺键时返回空集合。
        /// </summary>
        IReadOnlyCollection<TId> Get(TKey key);

        /// <summary>
        /// 查找指定键的实体 ID 集合；成功时输出非空集合。
        /// </summary>
        bool TryGet(TKey key, [NotNullWhen(true)] out IReadOnlyCollection<TId>? entities);
    }
}

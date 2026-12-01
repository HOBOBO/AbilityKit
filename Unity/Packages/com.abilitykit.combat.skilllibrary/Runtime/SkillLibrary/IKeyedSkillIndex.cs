#nullable enable
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 按分类键读取技能主键的索引契约。
    /// </summary>
    public interface IKeyedSkillIndex<TIndexKey, TKey>
    {
        /// <summary>
        /// 获取分类下的主键；缺少分类时返回空集合。
        /// </summary>
        IReadOnlyCollection<TKey> Get(TIndexKey key);

        /// <summary>
        /// 查询分类是否存在；命中时输出非空的主键集合。
        /// </summary>
        bool TryGet(TIndexKey key, [NotNullWhen(true)] out IReadOnlyCollection<TKey>? skills);
    }
}

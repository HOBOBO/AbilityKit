#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 由通知双方约定的技能更新数据，不决定内建索引的分类差分。
    /// </summary>
    public readonly struct SkillUpdate
    {
        /// <summary>
        /// 由调用方定义的更新类型编号。
        /// </summary>
        public readonly int Type;

        /// <summary>
        /// 可为空的原始载荷；构造时不复制对象。
        /// </summary>
        public readonly object? Payload;

        /// <summary>
        /// 创建更新通知，不校验类型编号与载荷的对应关系。
        /// </summary>
        public SkillUpdate(int type, object? payload)
        {
            Type = type;
            Payload = payload;
        }

        /// <summary>
        /// 读取非空且匹配指定类型的载荷；不匹配时抛出转换异常。
        /// </summary>
        public T GetPayload<T>()
        {
            return Payload is T v ? v : throw new InvalidCastException($"Payload is not {typeof(T).Name}");
        }

        /// <summary>
        /// 尝试读取非空且匹配指定类型的载荷；失败时输出类型默认值。
        /// </summary>
        public bool TryGetPayload<T>([MaybeNullWhen(false)] out T value)
        {
            if (Payload is T v)
            {
                value = v;
                return true;
            }

            value = default;
            return false;
        }
    }
}

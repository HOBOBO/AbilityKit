#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 由调用方约定类型和载荷的实体更新通知，不定义序列化格式或内建分类写入规则。
    /// </summary>
    public readonly struct EntityUpdate
    {
        /// <summary>
        /// 用于索引筛选的更新类型，由通知双方约定。
        /// </summary>
        public readonly int Type;

        /// <summary>
        /// 更新载荷，可以为空；不复制载荷对象。
        /// </summary>
        public readonly object? Payload;

        /// <summary>
        /// 创建更新通知，不校验类型编号与载荷之间的对应关系。
        /// </summary>
        public EntityUpdate(int type, object? payload)
        {
            Type = type;
            Payload = payload;
        }

        /// <summary>
        /// 读取兼容指定类型的非空载荷；空载荷或类型不匹配时抛出转换异常。
        /// </summary>
        public T GetPayload<T>()
        {
            return Payload is T v ? v : throw new InvalidCastException($"Payload is not {typeof(T).Name}");
        }

        /// <summary>
        /// 尝试读取兼容指定类型的非空载荷；失败时输出类型默认值。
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

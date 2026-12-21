using System;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 运行时参数值类型枚举
    /// </summary>
    public enum ArgValueKind
    {
        /// <summary>
        /// 未声明具体参数类型。
        /// </summary>
        None = 0,
        /// <summary>
        /// 整数参数。
        /// </summary>
        Int = 1,
        /// <summary>
        /// 浮点数参数。
        /// </summary>
        Float = 2,
        /// <summary>
        /// 布尔参数。
        /// </summary>
        Bool = 3,
        /// <summary>
        /// 字符串参数。
        /// </summary>
        String = 4,
        /// <summary>
        /// 由调用方解释的对象参数。
        /// </summary>
        Object = 5
    }

    /// <summary>
    /// 运行时参数条目（核心版本，不依赖 Unity）
    /// Unity 实现使用 GlobalVarEntry 或 engine 包中的 ArgRuntimeEntry
    /// </summary>
    [Serializable]
    public class ArgRuntimeEntryCore
    {
        /// <summary>
        /// 供运行时调用方查找的参数键。
        /// </summary>
        public string Key;
        /// <summary>
        /// 参数声明的类型标记；设置此字段不会转换或校验实际值。
        /// </summary>
        public ArgValueKind Kind;
        /// <summary>
        /// 保存的装箱值或对象引用，允许为空。
        /// </summary>
        public object Value;

        /// <summary>
        /// 原样返回保存的对象，不按类型标记转换。
        /// </summary>
        public object GetBoxedValue()
        {
            return Value;
        }

        /// <summary>
        /// 创建参数条目的浅拷贝，保留键和类型标记，并共享保存的对象引用。
        /// </summary>
        public ArgRuntimeEntryCore Clone()
        {
            return new ArgRuntimeEntryCore
            {
                Key = Key,
                Kind = Kind,
                Value = Value
            };
        }
    }
}

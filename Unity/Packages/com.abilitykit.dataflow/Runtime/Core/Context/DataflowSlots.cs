using System;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 数据流上下文数据槽位接口
    /// 用于定义上下文可以存储的数据类型
    /// </summary>
    public interface IDataflowSlot
    {
        /// <summary>
        /// 槽位名称；默认上下文同时使用值类型区分同名槽位。
        /// </summary>
        string Name { get; }

        /// <summary>
        /// 槽位类型
        /// </summary>
        Type ValueType { get; }
    }

    /// <summary>
    /// 强类型数据槽位
    /// </summary>
    /// <typeparam name="T">数据类型</typeparam>
    public class DataflowSlot<T> : IDataflowSlot
    {
        /// <summary>
        /// 返回构造时提供的非空白名称，不修改大小写。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 返回槽位的 CLR 值类型；默认上下文以名称和此类型共同定位存储。
        /// </summary>
        public Type ValueType => typeof(T);

        private readonly Func<T> _defaultFactory;

        /// <summary>
        /// 创建数据槽位
        /// </summary>
        /// <param name="name">槽位名称（建议使用 PascalCase）</param>
        public DataflowSlot(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("A non-empty slot name is required.", nameof(name));
            Name = name;
        }

        /// <summary>
        /// 创建带默认值的槽位
        /// </summary>
        public DataflowSlot(string name, T defaultValue)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("A non-empty slot name is required.", nameof(name));
            Name = name;
            _defaultFactory = () => defaultValue;
        }

        /// <summary>
        /// 创建带默认工厂的槽位
        /// </summary>
        public DataflowSlot(string name, Func<T> defaultFactory)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("A non-empty slot name is required.", nameof(name));
            Name = name;
            _defaultFactory = defaultFactory ?? throw new ArgumentNullException(nameof(defaultFactory));
        }

        /// <summary>
        /// 构造时配置了工厂则每次调用工厂，否则返回类型默认值；不把结果写回上下文。
        /// </summary>
        public T GetDefault()
        {
            return _defaultFactory != null ? _defaultFactory() : default;
        }

        /// <summary>
        /// 隐式转换为槽位名称
        /// </summary>
        public static implicit operator string(DataflowSlot<T> slot)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            return slot.Name;
        }

        /// <summary>
        /// 返回槽位名称，不附加类型信息。
        /// </summary>
        public override string ToString() => Name;
    }

}

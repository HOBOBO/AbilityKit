using System;
using System.Collections.Generic;

namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 数据流上下文默认实现
    /// 提供强类型的数据存储和访问
    /// </summary>
    public class DataflowContext : IDataflowContext
    {
        /// <summary>
        /// 以槽位名称和 CLR 值类型作为字典键；名称使用序号比较，不以槽位对象的引用区分。
        /// </summary>
        private readonly struct SlotKey : IEquatable<SlotKey>
        {
            public SlotKey(string name, Type valueType)
            {
                Name = name;
                ValueType = valueType;
            }

            private string Name { get; }
            private Type ValueType { get; }

            public bool Equals(SlotKey other)
            {
                return ValueType == other.ValueType &&
                       string.Equals(Name, other.Name, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is SlotKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (StringComparer.Ordinal.GetHashCode(Name) * 397) ^ ValueType.GetHashCode();
                }
            }
        }

        /// <summary>
        /// 内部数据存储（使用槽位名称和数据类型作为键）
        /// </summary>
        private readonly Dictionary<SlotKey, object> _data = new Dictionary<SlotKey, object>();

        /// <summary>
        /// 数据流请求的源对象
        /// </summary>
        private object _source;

        /// <summary>
        /// 执行是否被中断
        /// </summary>
        private bool _isAborted;

        /// <summary>
        /// 返回当前请求源对象；未设置或重置后为空引用。
        /// </summary>
        public object Source => _source;

        /// <summary>
        /// 获取或设置中断标志；管线在处理器执行边界检查该标志。
        /// </summary>
        public bool IsAborted
        {
            get => _isAborted;
            set => _isAborted = value;
        }

        /// <summary>
        /// 保存源对象的引用，允许传入空引用。
        /// </summary>
        public void SetSource(object source)
        {
            _source = source;
        }

        /// <summary>
        /// 设置中断标志，不会强制打断正在运行的处理器。
        /// </summary>
        public void Abort()
        {
            _isAborted = true;
        }

        /// <summary>
        /// 读取槽位，未写入时使用该槽位的默认规则；已写入空值不触发回退。
        /// </summary>
        public T GetData<T>(DataflowSlot<T> slot)
        {
            if (slot == null)
            {
                throw new ArgumentNullException(nameof(slot));
            }

            if (_data.TryGetValue(GetKey(slot), out var value))
            {
                return value == null ? default : (T)value;
            }
            return slot.GetDefault();
        }

        /// <summary>
        /// 读取槽位，未写入时返回本次提供的回退值，不调用槽位默认工厂。
        /// </summary>
        public T GetData<T>(DataflowSlot<T> slot, T defaultValue)
        {
            if (slot == null)
            {
                throw new ArgumentNullException(nameof(slot));
            }

            if (_data.TryGetValue(GetKey(slot), out var value))
            {
                return value == null ? default : (T)value;
            }
            return defaultValue;
        }

        /// <summary>
        /// 按名称和类型写入或覆盖槽位；显式写入的空值仍视为已写入。
        /// </summary>
        public void SetData<T>(DataflowSlot<T> slot, T value)
        {
            if (slot == null)
            {
                throw new ArgumentNullException(nameof(slot));
            }
            _data[GetKey(slot)] = value;
        }

        /// <summary>
        /// 仅尝试读取已写入的槽位，不回退到槽位默认值；存储的空值也算命中。
        /// </summary>
        public bool TryGetData<T>(DataflowSlot<T> slot, out T value)
        {
            if (slot == null)
            {
                throw new ArgumentNullException(nameof(slot));
            }

            if (_data.TryGetValue(GetKey(slot), out var obj))
            {
                value = obj == null ? default : (T)obj;
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>
        /// 检查名称和类型对应的槽位是否已写入；空槽位参数返回假。
        /// </summary>
        public bool ContainsData<T>(DataflowSlot<T> slot)
        {
            if (slot == null)
            {
                return false;
            }
            return _data.ContainsKey(GetKey(slot));
        }

        /// <summary>
        /// 调用重置入口，默认清空所有槽位、源对象和中断标志。
        /// </summary>
        public void Clear()
        {
            Reset();
        }

        /// <summary>
        /// 清空槽位和源对象，并恢复未中断状态，供上下文复用。
        /// </summary>
        public virtual void Reset()
        {
            _data.Clear();
            _source = null;
            _isAborted = false;
        }

        private static SlotKey GetKey<T>(DataflowSlot<T> slot)
        {
            return new SlotKey(slot.Name, typeof(T));
        }
    }
}

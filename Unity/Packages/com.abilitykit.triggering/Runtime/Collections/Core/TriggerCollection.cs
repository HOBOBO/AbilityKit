using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Collections
{
    /// <summary>
    /// 为扩展返回的查询结果提供固定的数组快照；构造时复制输入，之后只按索引读取。
    /// </summary>
    public sealed class TriggerCollection : IReadOnlyTriggerCollection
    {
        private readonly TriggerCollectionValue[] _values;

        /// <summary>
        /// 按索引复制输入值；空输入得到空集合，值槽类别不匹配时拒绝构造。
        /// </summary>
        public TriggerCollection(
            TriggerCollectionValueKind valueKind,
            IReadOnlyList<TriggerCollectionValue> values,
            string elementTypeId = null)
        {
            ValueKind = valueKind;
            ElementTypeId = elementTypeId ?? string.Empty;
            if (values == null || values.Count == 0)
            {
                _values = Array.Empty<TriggerCollectionValue>();
                return;
            }

            _values = new TriggerCollectionValue[values.Count];
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i].Kind != valueKind)
                    throw new ArgumentException(
                        $"Collection element kind mismatch at index {i}: expected={valueKind}, actual={values[i].Kind}.",
                        nameof(values));
                _values[i] = values[i];
            }
        }

        /// <summary>
        /// 当前可读取的元素数；有效索引从零开始且小于该值。
        /// </summary>
        public int Count => _values.Length;
        /// <summary>
        /// 集合内元素共同使用的值槽类别。
        /// </summary>
        public TriggerCollectionValueKind ValueKind { get; }
        /// <summary>
        /// 宿主用于识别元素业务类型的可选标识，不改变基础值槽。
        /// </summary>
        public string ElementTypeId { get; }

        /// <summary>
        /// 读取指定索引的元素；越界时返回 false 和默认值，不抛索引异常。
        /// </summary>
        public bool TryGetValue(int index, out TriggerCollectionValue value)
        {
            if ((uint)index >= (uint)_values.Length)
            {
                value = default;
                return false;
            }

            value = _values[index];
            return true;
        }

        /// <summary>
        /// 将整数序列逐项转换为数值元素并装入新集合，不保留输入列表引用。
        /// </summary>
        public static TriggerCollection FromInt32(IReadOnlyList<int> values, string elementTypeId = null)
        {
            if (values == null || values.Count == 0)
                return new TriggerCollection(
                    TriggerCollectionValueKind.Number,
                    Array.Empty<TriggerCollectionValue>(),
                    elementTypeId);

            var converted = new TriggerCollectionValue[values.Count];
            for (var i = 0; i < values.Count; i++)
                converted[i] = TriggerCollectionValue.FromNumber(values[i]);
            return new TriggerCollection(TriggerCollectionValueKind.Number, converted, elementTypeId);
        }
    }
}

using System;
using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 按名称存储强类型配置值，枚举顺序由底层排序字典决定。
    /// </summary>
    public sealed class PropertyBag
    {
        private readonly SortedDictionary<string, PropertyValue> _values = new();

        /// <summary>
        /// 当前属性的只读字典视图；不是快照，属性写入会反映到视图中。
        /// </summary>
        public IReadOnlyDictionary<string, PropertyValue> Values => _values;
        /// <summary>
        /// 按字典顺序枚举当前属性键名。
        /// </summary>
        public IEnumerable<string> Keys => _values.Keys;

        /// <summary>
        /// 尝试查找指定属性；不存在时返回 <see langword="false"/>，不创建条目。
        /// </summary>
        public bool TryGet(string name, out PropertyValue value) => _values.TryGetValue(name, out value!);
        /// <summary>
        /// 判断指定名称是否已配置，不检查其值类型。
        /// </summary>
        public bool ContainsKey(string name) => _values.ContainsKey(name);
        /// <summary>
        /// 写入或覆盖指定属性；不允许传入空值。
        /// </summary>
        public void Set(string name, PropertyValue value) => _values[name] = value ?? throw new ArgumentNullException(nameof(value));




    }
}

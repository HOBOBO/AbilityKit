using System;
using System.Collections.Generic;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 维护事件类型数值到名称的映射，并拒绝不同名称的哈希冲突。
    /// </summary>
    public sealed class RecordEventTypeRegistry
    {
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();

        /// <summary>
        /// 由名称派生类型；重复注册同名成功，冲突时返回假并保留原映射。
        /// </summary>
        public bool TryRegister(string name, out RecordEventType type)
        {
            type = RecordEventType.FromName(name);
            if (_names.TryGetValue(type.Value, out var existing))
            {
                return string.Equals(existing, name, StringComparison.Ordinal);
            }

            _names[type.Value] = name;
            return true;
        }

        /// <summary>
        /// 按事件类型查找已登记名称；返回值表示是否存在映射。
        /// </summary>
        public bool TryGetName(RecordEventType type, out string name)
        {
            return _names.TryGetValue(type.Value, out name);
        }
    }
}

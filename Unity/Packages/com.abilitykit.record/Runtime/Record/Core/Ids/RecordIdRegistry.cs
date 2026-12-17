using System;
using System.Collections.Generic;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 维护轨道标识与名称的映射，以检测注册时的名称哈希冲突。
    /// </summary>
    public sealed class RecordIdRegistry
    {
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();

        /// <summary>
        /// 由名称派生轨道标识；重复注册同名成功，冲突时返回假并保留原映射。
        /// </summary>
        public bool TryRegister(string name, out RecordTrackId id)
        {
            id = RecordTrackId.FromName(name);
            if (_names.TryGetValue(id.Value, out var existing))
            {
                /*
                 * 标识已登记时只接受序号比较相等的名称，避免冲突覆盖已有映射。
                 */
                return string.Equals(existing, name, StringComparison.Ordinal);
            }

            _names[id.Value] = name;
            return true;
        }

        /// <summary>
        /// 根据轨道标识查找已登记的名称；返回值表示是否存在映射。
        /// </summary>
        public bool TryGetName(RecordTrackId id, out string name)
        {
            return _names.TryGetValue(id.Value, out name);
        }
    }
}

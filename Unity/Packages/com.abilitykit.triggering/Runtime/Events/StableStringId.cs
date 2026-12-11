using System;
using System.Collections.Generic;
using AbilityKit.Core.Identifiers;

namespace AbilityKit.Triggering.Eventing
{
    /// <summary>
    /// 将字符串映射为稳定 ID，并在当前进程内检测不同原文产生的 ID 冲突。
    /// </summary>
    public static class StableStringId
    {
        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<int, string> Reverse = new Dictionary<int, string>();

        /// <summary>
        /// 按原始字符串计算 ID，不裁剪或改变大小写；空输入或与已登记原文冲突时抛出异常。
        /// </summary>
        public static int Get(string value)
        {
            if (string.IsNullOrEmpty(value)) throw new ArgumentException("Id string is null or empty", nameof(value));

            var id = StableHashV1.Fnv1a32Utf16NonNegative(value);
            lock (SyncRoot)
            {
                if (Reverse.TryGetValue(id, out var existing))
                {
                    if (!string.Equals(existing, value, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException($"StableStringId collision: '{existing}' and '{value}' => {id}");
                    }

                    return id;
                }

                Reverse[id] = value;
                return id;
            }
        }

    }
}

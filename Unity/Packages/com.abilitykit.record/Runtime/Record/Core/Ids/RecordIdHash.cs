using System;
using AbilityKit.Core.Identifiers;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 提供录制轨道与事件类型共用的稳定名称哈希。
    /// </summary>
    public static class RecordIdHash
    {
        /// <summary>
        /// 对名称的 UTF-8 字节计算三十二位 FNV-1a，不分配中间字节数组；空名称返回零。
        /// </summary>
        public static int Fnv1a32(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return StableHashV1.Fnv1a32Utf8(s);
        }
    }
}

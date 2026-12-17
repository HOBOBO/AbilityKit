using System;

namespace AbilityKit.Deterministic
{
    /// <summary>
    /// 按固定字节顺序对定点原始值计算 64 位 FNV-1a，用于模拟状态摘要或重演比对。
    /// 相同的原始值及追加顺序产生相同结果，不使用运行时对象哈希。
    /// 这是非密码学哈希，不保证不同输入得到不同结果。
    /// </summary>
    public static class DeterministicHash
    {
        /// <summary>
        /// 获取开始计算 64 位 FNV-1a 时使用的偏移基值，保留完整位型。
        /// </summary>
        public static long OffsetBasis => unchecked((long)0xCBF29CE484222325L);

        /// <summary>
        /// 获取每混入一个字节后使用的 64 位 FNV-1a 乘数。
        /// </summary>
        public static long Prime => unchecked((long)0x100000001B3L);

        /// <summary>
        /// 从最低有效字节开始依次混入原始整数的八个字节；乘法按 64 位截断。
        /// </summary>
        public static long Combine(long hash, long value)
        {
            unchecked
            {
                var current = hash;
                current = MixByte(current, (byte)value);
                current = MixByte(current, (byte)((long)((ulong)value >> 8)));
                current = MixByte(current, (byte)((long)((ulong)value >> 16)));
                current = MixByte(current, (byte)((long)((ulong)value >> 24)));
                current = MixByte(current, (byte)((long)((ulong)value >> 32)));
                current = MixByte(current, (byte)((long)((ulong)value >> 40)));
                current = MixByte(current, (byte)((long)((ulong)value >> 48)));
                current = MixByte(current, (byte)((long)((ulong)value >> 56)));
                return current;
            }
        }

        /// <summary>
        /// 将定点数的原始整数追加到当前哈希，不经过浮点换算。
        /// </summary>
        public static long Combine(long hash, Fixed64 value) => Combine(hash, value.RawValue);

        /// <summary>
        /// 按 X、Y 的固定顺序追加两个定点分量。
        /// </summary>
        public static long Combine(long hash, FixedVec2 value)
        {
            return Combine(Combine(hash, value.X), value.Y);
        }

        /// <summary>
        /// 按 X、Y、Z 的固定顺序追加三个定点分量。
        /// </summary>
        public static long Combine(long hash, FixedVec3 value)
        {
            return Combine(Combine(Combine(hash, value.X), value.Y), value.Z);
        }

        /// <summary>
        /// 从固定偏移基值开始计算单个定点数的哈希。
        /// </summary>
        public static long Hash(Fixed64 value) => Combine(OffsetBasis, value);

        /// <summary>
        /// 从固定偏移基值开始按分量顺序计算二维向量哈希。
        /// </summary>
        public static long Hash(FixedVec2 value) => Combine(OffsetBasis, value);

        /// <summary>
        /// 从固定偏移基值开始按分量顺序计算三维向量哈希。
        /// </summary>
        public static long Hash(FixedVec3 value) => Combine(OffsetBasis, value);

        private static long MixByte(long hash, byte value)
        {
            unchecked
            {
                hash ^= value;
                hash *= Prime;
                return hash;
            }
        }
    }
}

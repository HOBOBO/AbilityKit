using System;

namespace AbilityKit.Deterministic
{
    /// <summary>
    /// 使用 SplitMix64 初始化 xoroshiro128+ 随机流；实例非线程安全，由调用方独占或同步访问。
    /// </summary>
    public sealed class DeterministicRandom : IDeterministicRandomStream
    {
        private ulong _s0;
        private ulong _s1;

        /// <summary>
        /// 以指定种子创建随机流，原始抽样计数从零开始。
        /// </summary>
        public DeterministicRandom(ulong seed = 0x12345678UL)
        {
            SetSeed(seed);
        }

        /// <summary>
        /// 获取原始抽样计数，超过无符号 64 位上限时回到零；拒绝采样消耗的抽样也计入。
        /// </summary>
        public ulong Sequence { get; private set; }

        /// <summary>
        /// 获取最近一次初始化使用的种子；恢复推进状态不会修改该值。
        /// </summary>
        public ulong Seed { get; private set; }

        /// <summary>
        /// 以种子重新初始化两个状态值并清零抽样计数，不分配初始化对象。
        /// </summary>
        public void SetSeed(ulong seed)
        {
            Seed = seed;
            var splitMixState = seed;
            _s0 = NextSplitMix64(ref splitMixState);
            _s1 = NextSplitMix64(ref splitMixState);
            Sequence = 0;
        }

        /// <summary>
        /// 获取两个原始状态值和抽样计数；不推进随机流，也不返回种子元信息。
        /// </summary>
        public void CaptureState(out ulong s0, out ulong s1, out ulong sequence)
        {
            s0 = _s0;
            s1 = _s1;
            sequence = Sequence;
        }

        /// <summary>
        /// 按原值恢复同一算法捕获的状态；不校验来值、不重播抽样，也不修改种子元信息。
        /// </summary>
        public void RestoreState(ulong s0, ulong s1, ulong sequence)
        {
            _s0 = s0;
            _s1 = s1;
            Sequence = sequence;
        }

        /// <summary>
        /// 消耗一次原始抽样，按模 2^64 计算输出和计数。
        /// </summary>
        public ulong NextUInt64()
        {
            Sequence = unchecked(Sequence + 1UL);
            return NextRaw();
        }

        /// <summary>
        /// 在左闭右开区间内抽取整数；拒绝采样可能消耗多次原始抽样。
        /// </summary>
        /// <exception cref="ArgumentException">下界不小于上界；不会推进随机流。</exception>
        public int NextInt32(int minInclusive, int maxExclusive)
        {
            if (minInclusive >= maxExclusive)
            {
                throw new ArgumentException("Minimum must be less than maximum.", nameof(minInclusive));
            }

            var range = (ulong)((long)maxExclusive - minInclusive);
            /*
             * 通过无符号回绕求 2^64 除以区间宽度的余数，丢弃会造成取模偏差的前缀。
             */
            var threshold = unchecked(0UL - range) % range;
            ulong value;

            do
            {
                value = NextUInt64();
            }
            while (value < threshold);

            return checked((int)((long)(value % range) + minInclusive));
        }

        /// <summary>
        /// 消耗一次原始抽样，返回左闭右开单位区间内的 Q32.32 值。
        /// </summary>
        public Fixed64 NextFixed01()
        {
            var raw = (long)(NextUInt64() >> 32);
            return Fixed64.FromRaw(raw);
        }

        /// <summary>
        /// 在左闭右开区间内抽取定点值；先计算区间宽度，再消耗一次原始抽样。
        /// </summary>
        /// <exception cref="ArgumentException">下界不小于上界；不会推进随机流。</exception>
        /// <exception cref="OverflowException">区间宽度或定点中间运算溢出；若计算宽度时溢出，不推进随机流。</exception>
        public Fixed64 NextFixed(Fixed64 minInclusive, Fixed64 maxExclusive)
        {
            if (minInclusive >= maxExclusive)
            {
                throw new ArgumentException("Minimum must be less than maximum.", nameof(minInclusive));
            }

            return minInclusive + ((maxExclusive - minInclusive) * NextFixed01());
        }

        /// <summary>
        /// 消耗一次原始抽样，返回左闭右开单位区间内的单精度值。
        /// </summary>
        public float NextFloat01()
        {
            var value = NextUInt64() >> 40;
            return value * (1f / 16777216f);
        }

        /// <summary>
        /// 由根种子和稳定的业务域标识派生种子；不访问随机流实例，也不保证无碰撞。
        /// </summary>
        public static ulong DeriveSeed(ulong rootSeed, ulong scope)
        {
            unchecked
            {
                var value = rootSeed ^ (scope + 0x9E3779B97F4A7C15UL + (rootSeed << 6) + (rootSeed >> 2));
                value ^= value >> 30;
                value *= 0xBF58476D1CE4E5B9UL;
                value ^= value >> 27;
                value *= 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }

        private ulong NextRaw()
        {
            var result = unchecked(_s0 + _s1);
            var mixed = _s0 ^ _s1;
            _s0 = RotateLeft(_s0, 55) ^ mixed ^ (mixed << 14);
            _s1 = RotateLeft(mixed, 36);
            return result;
        }

        private static ulong RotateLeft(ulong value, int count)
        {
            return (value << count) | (value >> (64 - count));
        }

        private static ulong NextSplitMix64(ref ulong state)
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                var mixed = (state ^ (state >> 30)) * 0xBF58476D1CE4E5B9UL;
                mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
                return mixed ^ (mixed >> 31);
            }
        }
    }
}

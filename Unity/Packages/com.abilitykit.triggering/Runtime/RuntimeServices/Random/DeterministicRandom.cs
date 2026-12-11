using AbilityKit.Deterministic;

namespace AbilityKit.Triggering.Runtime.Random
{
    /// <summary>
    /// 保留 Triggering 的兼容随机接口，实际随机算法由与其他运行时共享的确定性包提供。
    /// </summary>
    public sealed class DeterministicRandom : IRandomProvider
    {
        private readonly AbilityKit.Deterministic.DeterministicRandom _stream;

        /// <summary>
        /// 以指定的无符号种子创建独立随机流，兼容原有 32 位种子入口。
        /// </summary>
        public DeterministicRandom(uint seed = 0x12345678)
        {
            _stream = new AbilityKit.Deterministic.DeterministicRandom(seed);
        }

        /// <summary>
        /// 用于初始化当前流的种子。
        /// </summary>
        public ulong Seed => _stream.Seed;
        /// <summary>
        /// 当前流的完整 64 位抽取序号。
        /// </summary>
        public ulong Sequence => _stream.Sequence;
        /// <summary>
        /// 兼容旧接口的低 32 位序号，超过范围时截断。
        /// </summary>
        public uint CurrentSequence => unchecked((uint)_stream.Sequence);

        /// <summary>
        /// 重新初始化共享算法的随机流并重置抽取进度；保留原有 32 位种子调用方式。
        /// </summary>
        public void SetSeed(uint seed) => _stream.SetSeed(seed);
        /// <summary>
        /// 重新初始化共享算法的随机流并重置抽取进度；保留原有 32 位种子调用方式。
        /// </summary>
        public void SetSeed(ulong seed) => _stream.SetSeed(seed);
        /// <summary>
        /// 推进随机流并取得下一个 64 位无符号值。
        /// </summary>
        public ulong NextUInt64() => _stream.NextUInt64();
        /// <summary>
        /// 推进随机流并取得下界包含、上界排除的整数。
        /// </summary>
        public int NextInt32(int minInclusive, int maxExclusive) => _stream.NextInt32(minInclusive, maxExclusive);
        /// <summary>
        /// 从底层随机流采样零到一的值，包含零、不包含一。
        /// </summary>
        public float NextFloat01() => _stream.NextFloat01();
        /// <summary>
        /// 取得恢复本地随机流所需的两段状态及当前抽取序号。
        /// </summary>
        public void CaptureState(out ulong state0, out ulong state1, out ulong sequence) => _stream.CaptureState(out state0, out state1, out sequence);
        /// <summary>
        /// 将捕获的状态及序号交回同一算法的底层随机流，不重演抽取过程。
        /// </summary>
        public void RestoreState(ulong state0, ulong state1, ulong sequence) => _stream.RestoreState(state0, state1, sequence);

        /// <summary>
        /// 兼容旧接口，使用下界包含、上界排除的整数范围。
        /// </summary>
        public int Next(int min, int max) => NextInt32(min, max);
        /// <summary>
        /// 兼容旧接口，按零到一的半开区间取样。
        /// </summary>
        public float NextFloat() => NextFloat01();
    }
}

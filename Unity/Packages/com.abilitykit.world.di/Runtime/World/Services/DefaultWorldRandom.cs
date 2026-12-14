using AbilityKit.Deterministic;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 以确定性随机流实现世界抽样服务；调用方应串行访问，并保持种子、状态与抽样顺序一致。
    /// </summary>
    public sealed class DefaultWorldRandom : IWorldRandom
    {
        private readonly DeterministicRandom _random;

        /// <summary>
        /// 以零为种子初始化随机流，原始抽样计数从零开始。
        /// </summary>
        public DefaultWorldRandom()
        {
            _random = new DeterministicRandom(0);
        }

        /// <summary>
        /// 将整数的低 32 位按无符号值解释为种子；负整数不做符号扩展。
        /// </summary>
        public DefaultWorldRandom(int seed)
        {
            _random = new DeterministicRandom(unchecked((ulong)(uint)seed));
        }

        /// <summary>
        /// 返回最近一次初始化使用的种子；恢复推进状态不改写种子。
        /// </summary>
        public ulong Seed => _random.Seed;
        /// <summary>
        /// 返回原始抽样次数，包括被拒绝的抽样；超过无符号 64 位上限时回到零。
        /// </summary>
        public ulong Sequence => _random.Sequence;

        /// <summary>
        /// 按指定种子重建推进状态并清零抽样计数。
        /// </summary>
        public void SetSeed(ulong seed) => _random.SetSeed(seed);
        /// <summary>
        /// 推进一次随机流并返回原始无符号抽样值。
        /// </summary>
        public ulong NextUInt64() => _random.NextUInt64();
        /// <summary>
        /// 在左闭右开区间抽取整数，拒绝采样可能多次推进；非法区间抛出异常且不推进。
        /// </summary>
        public int NextInt32(int minInclusive, int maxExclusive) => _random.NextInt32(minInclusive, maxExclusive);
        /// <summary>
        /// 读取两个内部状态值与抽样计数；不推进随机流，也不包含种子。
        /// </summary>
        public void CaptureState(out ulong state0, out ulong state1, out ulong sequence) => _random.CaptureState(out state0, out state1, out sequence);
        /// <summary>
        /// 原样恢复相同算法捕获的状态与计数，不校验来值也不改写种子。
        /// </summary>
        public void RestoreState(ulong state0, ulong state1, ulong sequence) => _random.RestoreState(state0, state1, sequence);

        /// <summary>
        /// 按与整数抽样入口相同的规则和随机流抽样；下界必须小于上界。
        /// </summary>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            return _random.NextInt32(minInclusive, maxExclusive);
        }

        /// <summary>
        /// 推进一次随机流并返回大于等于零且小于一的单精度值。
        /// </summary>
        public float NextFloat01()
        {
            return _random.NextFloat01();
        }
    }
}

namespace AbilityKit.Deterministic
{
    /// <summary>
    /// 供运行时共享的确定性随机流契约；实现须能无损捕获和恢复自身的推进状态。
    /// </summary>
    public interface IDeterministicRandomStream
    {
        /// <summary>
        /// 获取初始化随机流所用的种子元信息。
        /// </summary>
        ulong Seed { get; }

        /// <summary>
        /// 获取已消耗的原始抽样计数；一次有界采样可能消耗多次抽样。
        /// </summary>
        ulong Sequence { get; }

        /// <summary>
        /// 重新以指定种子初始化随机流并清零抽样计数。
        /// </summary>
        void SetSeed(ulong seed);

        /// <summary>
        /// 消耗一次原始抽样并返回无符号 64 位输出。
        /// </summary>
        ulong NextUInt64();

        /// <summary>
        /// 采样左闭右开整数区间；下界必须小于上界。
        /// </summary>
        int NextInt32(int minInclusive, int maxExclusive);

        /// <summary>
        /// 采样左闭右开的单位区间，返回单精度值。
        /// </summary>
        float NextFloat01();

        /// <summary>
        /// 取得恢复随机流所需的两个原始状态值和抽样计数，不推进随机流。
        /// </summary>
        void CaptureState(out ulong state0, out ulong state1, out ulong sequence);

        /// <summary>
        /// 恢复由同一算法捕获的推进状态，使后续抽样从捕获位置接续。
        /// </summary>
        void RestoreState(ulong state0, ulong state1, ulong sequence);
    }
}

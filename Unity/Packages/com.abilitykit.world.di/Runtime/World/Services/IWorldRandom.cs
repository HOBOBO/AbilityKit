using AbilityKit.Deterministic;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 为世界提供可重设种子、捕获和恢复推进状态的确定性随机流。
    /// </summary>
    public interface IWorldRandom : IDeterministicRandomStream
    {
        /// <summary>
        /// 从包含下界、不包含上界的区间抽取整数。
        /// </summary>
        int NextInt(int minInclusive, int maxExclusive);
    }
}

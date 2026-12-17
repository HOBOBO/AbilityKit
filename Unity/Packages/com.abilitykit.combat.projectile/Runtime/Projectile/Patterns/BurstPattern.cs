using System.Collections.Generic;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 在一轮发射中复用同一组位置和方向，按顺序生成多个槽位；不是跨帧连发任务。
    /// </summary>
    public sealed class BurstPattern : IProjectileSpawnPattern
    {
        private readonly int _count;

        internal int Count => _count;

        /// <summary>
        /// 设置单轮槽位数；非正值按一枚处理。
        /// </summary>
        public BurstPattern(int count)
        {
            _count = count <= 0 ? 1 : count;
        }

        /// <summary>
        /// 按从零开始的槽位索引追加生成参数，不清空已有结果；传入空引用时无操作。
        /// </summary>
        public void Build(in ProjectileSpawnParams baseSpawn, List<ProjectileSpawnParams> results)
        {
            if (results == null) return;

            for (int i = 0; i < _count; i++)
            {
                results.Add(baseSpawn.WithPatternSlot(i, _count));
            }
        }
    }
}

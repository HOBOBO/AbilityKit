using System.Collections.Generic;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 将一轮基准发射展开为单个阵型槽位。
    /// </summary>
    public sealed class SingleShotPattern : IProjectileSpawnPattern
    {
        /// <summary>
        /// 追加槽位索引为零、总数为一的生成参数；传入空引用时无操作。
        /// </summary>
        public void Build(in ProjectileSpawnParams baseSpawn, List<ProjectileSpawnParams> results)
        {
            if (results == null) return;
            results.Add(baseSpawn.WithPatternSlot(0, 1));
        }
    }
}

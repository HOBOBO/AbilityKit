using System;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 按弹体剩余命中次数决定是否退出；策略实例只保存初始预算，不持有每枚弹体的计数。
    /// </summary>
    public sealed class PierceHitPolicy : IProjectileHitPolicy
    {
        /// <summary>
        /// 剩余命中预算未设置为正值时使用的初始次数。
        /// </summary>
        public readonly int MaxHits;

        /// <summary>
        /// 创建带正命中预算的策略实例。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">预算小于一。</exception>
        public PierceHitPolicy(int maxHits)
        {
            if (maxHits < 1) throw new ArgumentOutOfRangeException(nameof(maxHits));
            MaxHits = maxHits;
        }

        /// <summary>
        /// 当前预算非正时先回填初始次数，再扣除本次命中；扣完后预算耗尽则要求退出。
        /// </summary>
        public bool ShouldExitOnHit(in ProjectileHitEvent hit, ref int hitsRemaining)
        {
            if (hitsRemaining <= 0) hitsRemaining = MaxHits;

            hitsRemaining--;
            return hitsRemaining <= 0;
        }
    }
}

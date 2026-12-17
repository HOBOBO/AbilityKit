namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 将交给策略处理的首次命中视为飞行终点。
    /// </summary>
    public sealed class ExitOnHitPolicy : IProjectileHitPolicy
    {
        /// <summary>
        /// 可由多个弹体共用的无状态策略实例。
        /// </summary>
        public static readonly ExitOnHitPolicy Instance = new ExitOnHitPolicy();

        private ExitOnHitPolicy() { }

        /// <summary>
        /// 将本弹体的剩余命中数置零，始终要求退出。
        /// </summary>
        public bool ShouldExitOnHit(in ProjectileHitEvent hit, ref int hitsRemaining)
        {
            hitsRemaining = 0;
            return true;
        }
    }
}

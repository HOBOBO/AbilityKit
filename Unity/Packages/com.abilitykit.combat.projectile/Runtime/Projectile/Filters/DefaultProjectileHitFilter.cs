using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 默认命中过滤器，仅排除零碰撞体标识，不检查所属方、队伍或帧号。
    /// </summary>
    public sealed class DefaultProjectileHitFilter : IProjectileHitFilter
    {
        /// <summary>
        /// 可在多个投射物之间共用的无状态实例；快照以零键表示该默认行为。
        /// </summary>
        public static readonly DefaultProjectileHitFilter Instance = new DefaultProjectileHitFilter();

        private DefaultProjectileHitFilter() { }

        /// <summary>
        /// 碰撞体标识非零时返回真；冷却、去重和命中预算仍由世界处理。
        /// </summary>
        public bool ShouldHit(int ownerId, ColliderId collider, int frame)
        {
            return collider.Value != 0;
        }
    }
}

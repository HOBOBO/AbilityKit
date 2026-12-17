using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 定义使用一份生成参数发射单枚弹体的入口，不负责构建发射阵型或安排未来发射。
    /// </summary>
    public interface IProjectileEmitter
    {
        /// <summary>
        /// 提交单枚弹体的生成参数。
        /// </summary>
        /// <returns>创建的弹体标识。</returns>
        ProjectileId Emit(in ProjectileSpawnParams spawn);
    }
}

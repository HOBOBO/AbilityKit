using System.Collections.Generic;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 将一轮发射的基准参数展开为待生成的弹体参数，不创建活动弹体。
    /// </summary>
    public interface IProjectileSpawnPattern
    {
        /// <summary>
        /// 将这一轮的生成参数追加到调用方提供的结果列表。
        /// </summary>
        void Build(in ProjectileSpawnParams baseSpawn, List<ProjectileSpawnParams> results);
    }

    /// <summary>
    /// 在发射调度到期时提供该轮使用的模式，允许根据基准参数和实际帧动态选择。
    /// </summary>
    public interface IProjectileSpawnPatternProvider
    {
        /// <summary>
        /// 获取指定帧使用的模式；返回空引用时调度本轮跳过，不消耗次数或推迟任务的到期帧。
        /// </summary>
        IProjectileSpawnPattern GetPattern(in ProjectileSpawnParams baseSpawn, int frame);
    }
}

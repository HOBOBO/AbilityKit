using System;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 决定默认碰撞响应接受命中后，弹体是退出还是继续；显式的命中即停和命中后继续响应会跳过策略。
    /// </summary>
    public interface IProjectileHitPolicy
    {
        /// <summary>
        /// 根据接触信息更新该弹体的剩余命中预算，并决定是否退出。
        /// </summary>
        /// <param name="hit">本次接触载荷；运行时将此载荷的命中计数设为零，累计次数以交付的命中通知为准。</param>
        /// <param name="hitsRemaining">本弹体的剩余命中预算，可由策略改写。</param>
        /// <returns>为真时因命中退出；否则允许后续运动逻辑继续处理。</returns>
        bool ShouldExitOnHit(in ProjectileHitEvent hit, ref int hitsRemaining);
    }

    /// <summary>
    /// 标记一个 <see cref="IProjectileHitPolicy"/> 实现为可注册的命中策略扩展点。
    /// 与 targeting 的 <c>TargetRuleAttribute</c> / PlanAction 的 <c>PlanActionModuleAttribute</c>
    /// 保持同一套「特性 + 注册表」约定，使命中策略可以在项目侧扩展而不必修改框架包。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class ProjectileHitPolicyAttribute : Attribute
    {
        /// <summary>
        /// 记录用于扫描注册的种类标识；是否与内置种类冲突由注册时检查。
        /// </summary>
        public ProjectileHitPolicyAttribute(int kind)
        {
            Kind = kind;
        }

        /// <summary>
        /// 自定义命中策略的整数种类，需与发射配置使用的值一致。
        /// </summary>
        public int Kind { get; }
    }

}

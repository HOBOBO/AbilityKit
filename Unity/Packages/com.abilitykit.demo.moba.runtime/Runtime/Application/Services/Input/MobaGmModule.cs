using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// MOBA 可选调试能力。一般输入不需要这些能力；业务执行语义仍在对应领域。
    /// </summary>
    public static class MobaGmCapabilities
    {
        /// <summary>
        /// 设置同一存活角色的位置与生命。
        /// </summary>
        public const string EditActor = "moba.gm.actor";
        /// <summary>
        /// 设置非生命资源；仅在接收端具备对应状态投影时启用。
        /// </summary>
        public const string EditOtherResources = "moba.gm.resources";
        /// <summary>
        /// 创建角色或切换英雄。预测回滚宿主不授予尚未支持的角色名单恢复资格。
        /// </summary>
        public const string Lifecycle = "moba.gm.lifecycle";
        /// <summary>
        /// 允许在训练用结算时间线上换英雄，不授权预测创建或其它生命周期命令。
        /// </summary>
        public const string SettledHeroReplacement = "moba.gm.settled-hero-replacement";
        /// <summary>
        /// 清除当前存活英雄的技能自身冷却，不包含共享、全局冷却和充能。
        /// </summary>
        public const string Cooldowns = "moba.gm.cooldowns";
    }

    /// <summary>
    /// 由宿主显式装配 GM 准入策略。不安装时受限命令拒绝，仍能识别协议与返回原因。
    /// 策略可由项目自行实现，模块不增加 System、帧历史或回滚 Provider。
    /// </summary>
    public sealed class MobaGmModule : IWorldModule
    {
        private readonly IWorldInputCommandPolicy _policy;

        /// <summary>
        /// 安装调用方持有的策略；可在输入线程上通过其公开接口调整准入开关。
        /// </summary>
        public MobaGmModule(IWorldInputCommandPolicy policy)
        {
            _policy = policy ?? throw new System.ArgumentNullException(nameof(policy));
        }

        /// <inheritdoc />
        public void Configure(WorldContainerBuilder builder) => builder.RegisterInstance<IWorldInputCommandPolicy>(_policy);
    }
}

using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 以当前逻辑动作的施法者为所有者启动无槽位的辅助技能。
    /// </summary>
    [PlanActionModule(order: MobaPlanActionModuleOrders.StartAuxiliarySkill)]
    public sealed class StartAuxiliarySkillPlanActionModule : MobaPlanActionModuleBase<StartAuxiliarySkillArgs, StartAuxiliarySkillPlanActionModule>
    {
        protected override IActionSchema<StartAuxiliarySkillArgs, IWorldResolver> Schema => StartAuxiliarySkillSchema.Instance;

        protected override void Execute(object triggerArgs, StartAuxiliarySkillArgs args, ExecCtx<IWorldResolver> ctx)
        {
            var skillId = args.SkillId;
            if (skillId <= 0 || !MobaPlanActionInputResolver.TryResolve(triggerArgs, ctx, out var input) ||
                !input.HasCasterActor || !ctx.Context.TryResolve<SkillCastCoordinator>(out var skills))
            {
                LogRejected(ctx, "requires a skill ID, caster and SkillCastCoordinator.");
                return;
            }

            var result = skills.TryCastAuxiliarySkill(input.CasterActorId, skillId);
            if (!result.Success) LogRejected(ctx, result.FailReason);
        }
    }
}

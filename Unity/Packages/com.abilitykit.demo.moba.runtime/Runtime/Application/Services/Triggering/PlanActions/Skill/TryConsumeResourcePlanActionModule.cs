using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("try_consume_resource", AuthoringDisplayName = "尝试独立周期付款", AuthoringCategory = "Action/Resource",
        AuthoringDisplayAfter = "amount", AuthoringDisplayFields = new[] { "resource_type" })]
    public readonly struct TryConsumeResourceArgs
    {
        public readonly ResourceType ResourceType;
        public readonly float Amount;
        public readonly int DeathCastSkillId;
        public readonly BlackboardWriteTarget Result;
        public TryConsumeResourceArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ResourceType.None, true, "resource_type", RequirePresenceOnly = true, ValidateEnum = false, AuthoringRequired = false, AuthoringOptionEnum = typeof(ResourceType))] ResourceType resourceType,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, true, "amount", RequirePresenceOnly = true)] float amount,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "death_cast_skill_id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId)] int deathCastSkillId,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, true, "result", RequirePresenceOnly = true, AuthoringRequired = false)] BlackboardWriteTarget result)
        { ResourceType = resourceType; Amount = amount; DeathCastSkillId = deathCastSkillId; Result = result; }
    }

    public sealed partial class TryConsumeResourceSchema { }

    /// <summary>Standalone periodic payment. Never skips payment because the originating Cast has an economy transaction.</summary>
    [PlanActionModule(order: 10)]
    public sealed class TryConsumeResourcePlanActionModule : MobaPlanActionModuleBase<TryConsumeResourceArgs, TryConsumeResourcePlanActionModule>
    {
        protected override IActionSchema<TryConsumeResourceArgs, IWorldResolver> Schema => TryConsumeResourceSchema.Instance;
        protected override void Execute(object triggerArgs, TryConsumeResourceArgs args, ExecCtx<IWorldResolver> ctx)
        {
            if (args.ResourceType == ResourceType.None || args.ResourceType == ResourceType.Hp ||
                args.Amount < 0 || float.IsNaN(args.Amount) || float.IsInfinity(args.Amount))
            { LogRejected(ctx, "Invalid periodic resource payment."); return; }
            if (!MobaPlanActionInputResolver.TryResolve(triggerArgs, ctx, out var input) || !input.HasCasterActor ||
                !ctx.Context.TryResolve<MobaActorLookupService>(out var actors) ||
                !actors.TryGetActorEntity(input.CasterActorId, out var actor) ||
                !ctx.Context.TryResolve<MobaCombatRulesService>(out var rules))
            { LogRejected(ctx, "Periodic payment requires a caster and combat rules."); return; }
            var alive = rules.IsAlive(actor);
            var freeMana = alive && args.ResourceType == ResourceType.Mana &&
                MobaResourceMutation.TryGetState(actor, ResourceType.Mana, out _) &&
                ctx.Context.TryResolve<MobaSkillEconomyService>(out var economy) &&
                economy.IsTrainingInfiniteMana(input.CasterActorId);
            var paid = freeMana || TryPay(actor, alive, args.ResourceType, args.Amount, args.DeathCastSkillId);
            if (!MobaPlanActionOutput.TryWrite(in ctx, in args.Result, paid ? 1 : 0, out var writeError))
                LogRejected(ctx, writeError);
        }

        public static bool TryPay(global::ActorEntity actor, bool alive, ResourceType resourceType, float amount, int deathCastSkillId)
        {
            if (actor == null || resourceType == ResourceType.None || resourceType == ResourceType.Hp ||
                !Enum.IsDefined(typeof(ResourceType), resourceType) || amount < 0 || float.IsNaN(amount) || float.IsInfinity(amount))
                return false;
            if (!alive)
                return deathCastSkillId > 0 && actor.hasCharacterHfsm &&
                    actor.characterHfsm.Runtime?.DeathCasting?.CanCast(actor, deathCastSkillId, admission: false) == true;
            return MobaResourceMutation.TryConsume(actor, resourceType, MobaResourceFixedConvert.ToFixed(amount), out _, out _);
        }
    }
}

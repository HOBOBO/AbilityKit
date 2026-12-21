using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema(TriggeringConstants.Actions.ExecuteTrigger,
        AuthoringDisplayName = "执行触发器", AuthoringCategory = "Action/Flow")]
    public readonly struct ExecuteTriggerArgs
    {
        public ExecuteTriggerArgs([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "trigger_id", "triggerId")] int triggerId)
        {
            TriggerId = triggerId;
        }

        public int TriggerId { get; }
    }

    /// <summary>
    /// 由触发器调用参数声明生成的动作 Schema。
    /// </summary>
    public sealed partial class ExecuteTriggerSchema { }

    [PlanActionModule(order: MobaPlanActionModuleOrders.ExecuteTrigger)]
    public sealed class ExecuteTriggerPlanActionModule :
        MobaPlanActionModuleBase<ExecuteTriggerArgs, ExecuteTriggerPlanActionModule>
    {
        protected override IActionSchema<ExecuteTriggerArgs, IWorldResolver> Schema => ExecuteTriggerSchema.Instance;

        protected override void Execute(object triggerArgs, ExecuteTriggerArgs args, ExecCtx<IWorldResolver> ctx)
        {
            if (triggerArgs == null || args.TriggerId <= 0) return;
            if (!TryResolveRequired(ctx, out MobaEffectExecutionService effects)) return;
            effects.ExecuteRulePlan(args.TriggerId, triggerArgs);
        }
    }
}

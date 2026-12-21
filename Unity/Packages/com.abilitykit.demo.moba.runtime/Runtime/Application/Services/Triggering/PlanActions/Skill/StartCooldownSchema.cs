using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed partial class StartCooldownSchema
    {
        /// <summary>
        /// 普通参数解析完成后，只为非正数的技能身份字段读取原事件载荷。
        /// </summary>
        private static StartCooldownArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_id", "skillid", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId)] int skillId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_slot", "skillslot", "slot")] int skillSlot,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "cooldown_ms", "cooldownms", "duration_ms", "durationms")] int cooldownMs,
            ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext)
        {
            if (skillId <= 0)
            {
                skillId = ReadCurrentPayloadInt(ctx, in parseContext, SkillRulePayloadFields.SkillId, SkillRulePayloadFields.FieldId);
            }

            if (skillSlot <= 0)
            {
                skillSlot = ReadCurrentPayloadInt(ctx, in parseContext, SkillRulePayloadFields.SkillSlot, SkillRulePayloadFields.FieldId);
            }

            return new StartCooldownArgs(skillId, skillSlot, cooldownMs);
        }

    }
}

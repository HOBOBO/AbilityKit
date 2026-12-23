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
            return new StartCooldownArgs(
                ResolveSkillIdentityField(skillId, SkillRulePayloadFields.SkillId, ctx, in parseContext),
                ResolveSkillIdentityField(skillSlot, SkillRulePayloadFields.SkillSlot, ctx, in parseContext),
                cooldownMs);
        }

        private static int ResolveSkillIdentityField(int parsedValue, string payloadField,
            ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext)
            => parsedValue > 0 ? parsedValue : ReadCurrentPayloadInt(ctx, in parseContext, payloadField, SkillRulePayloadFields.FieldId);
    }
}

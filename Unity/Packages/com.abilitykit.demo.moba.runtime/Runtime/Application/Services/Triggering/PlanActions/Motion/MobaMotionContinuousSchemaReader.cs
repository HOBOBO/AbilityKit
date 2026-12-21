using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 读取连续运动动作共用的参数组，不负责动作级校验与生命周期。
    /// </summary>
    internal abstract class MobaMotionContinuousSchemaReader : MobaPlanActionSchemaBase<MobaMotionContinuousSettings>
    {
        internal const string ProcessIdName = "continuous_process_id";
        internal const string TagTemplateIdName = "continuous_tag_template_id";
        internal const string TriggerIdsName = "trigger_ids";
        internal const string IntervalMsName = "interval_ms";
        internal const string IntervalTriggerIdsName = "interval_trigger_ids";

        private static readonly string[] ProcessId = { ProcessIdName, "continuousprocessid", "continuous_id", "continuousid" };
        private static readonly string[] TagTemplateId = { TagTemplateIdName, "continuoustagtemplateid", "tag_template_id", "tagtemplateid" };
        private static readonly string[] TriggerIds = { TriggerIdsName, "triggerids", "owner_trigger_ids", "ownertriggerids" };
        private static readonly string[] IntervalMs = { IntervalMsName, "intervalms", "interval" };
        private static readonly string[] IntervalTriggerIds = { IntervalTriggerIdsName, "intervaltriggerids", "interval_effect_ids", "intervaleffectids" };

        /// <summary>
        /// 沿用连续运动字段的原有缺省值、别名和正整数列表解析。
        /// </summary>
        [MobaPlanActionAuthoringField(ProcessIdName, MobaPlanActionArgKind.Int)]
        [MobaPlanActionAuthoringField(TagTemplateIdName, MobaPlanActionArgKind.Int)]
        [MobaPlanActionAuthoringField(TriggerIdsName, MobaPlanActionArgKind.PositiveIntList)]
        [MobaPlanActionAuthoringField(IntervalMsName, MobaPlanActionArgKind.Int)]
        [MobaPlanActionAuthoringField(IntervalTriggerIdsName, MobaPlanActionArgKind.PositiveIntList)]
        internal static MobaMotionContinuousSettings Read(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var continuousProcessId = ReadInt(namedArgs, ctx, 0, ProcessId);
            var continuousTagTemplateId = ReadInt(namedArgs, ctx, 0, TagTemplateId);
            var triggerIds = ReadPositiveInts(namedArgs, ctx, TriggerIds);
            var intervalMs = ReadInt(namedArgs, ctx, 0, IntervalMs);
            var intervalTriggerIds = ReadPositiveInts(namedArgs, ctx, IntervalTriggerIds);
            return new MobaMotionContinuousSettings(continuousProcessId, continuousTagTemplateId, triggerIds, intervalMs, intervalTriggerIds);
        }
    }
}

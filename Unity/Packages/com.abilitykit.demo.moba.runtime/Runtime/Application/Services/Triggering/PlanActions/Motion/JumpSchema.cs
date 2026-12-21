using AbilityKit.Demo.Moba.Services.Motion;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 声明跳跃参数的构造分组；运行时 Schema 与编辑器字段由生成器生成。
    /// </summary>
    public sealed partial class JumpSchema
    {
        internal const string MotionGroupIdName = "motion_group_id";
        internal const string LandingTriggerIdsName = "landing_trigger_ids";

        private static JumpArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "height", "jump_height", "jumpheight")] float height,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "duration_ms", "duration", "durationms")] float durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 10, false, "priority")] int priority,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "apply_to_caster", "applytocaster")] bool applyToCaster,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, MotionGroupIdName, "motiongroupid", "motion_group", "motiongroup", "group_id", "groupid")] int motionGroupId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "continuous", ReaderType = typeof(MobaMotionContinuousSchemaReader), ReaderMethod = nameof(MobaMotionContinuousSchemaReader.Read))]
            MobaMotionContinuousSettings continuous,
            [MobaPlanActionArg(MobaPlanActionArgKind.PositiveIntList, 0, false, LandingTriggerIdsName, "landingtriggerids", "landing_trigger_id", "landingtriggerid", "on_landing_trigger_ids", "onlandingtriggerids")] int[] landingTriggerIds)
            => new JumpArgs(height, durationMs, priority, applyToCaster, motionGroupId, continuous, landingTriggerIds);
    }
}

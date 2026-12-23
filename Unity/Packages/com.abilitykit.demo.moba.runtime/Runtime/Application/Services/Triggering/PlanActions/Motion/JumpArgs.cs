using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 跳跃动作的强类型参数；直接构造时保留调用方提供的落地触发器列表。
    /// </summary>
    [GenerateMobaPlanActionSchema(TriggeringConstants.Actions.Jump,
        AuthoringDisplayName = "跳跃", AuthoringCategory = "Action/Motion",
        AuthoringDisplayAfter = JumpSchema.MotionGroupIdName, AuthoringDisplayFields = new[] { JumpSchema.LandingTriggerIdsName })]
    public readonly struct JumpArgs
    {
        public readonly float Height;
        public readonly float DurationMs;
        public readonly int Priority;
        public readonly bool ApplyToCaster;
        public readonly int MotionGroupId;
        public readonly MobaMotionContinuousSettings Continuous;
        public readonly IReadOnlyList<int> LandingTriggerIds;

        public JumpArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "height", "jump_height", "jumpheight")] float height,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "duration_ms", "duration", "durationms")] float durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 10, false, "priority")] int priority = 10,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "apply_to_caster", "applytocaster")] bool applyToCaster = true,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, JumpSchema.MotionGroupIdName, "motiongroupid", "motion_group", "motiongroup", "group_id", "groupid")] int motionGroupId = 0,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "continuous", ReaderType = typeof(MobaMotionContinuousSchemaReader), ReaderMethod = nameof(MobaMotionContinuousSchemaReader.Read))]
            MobaMotionContinuousSettings continuous = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.PositiveIntList, 0, false, JumpSchema.LandingTriggerIdsName, "landingtriggerids", "landing_trigger_id", "landingtriggerid", "on_landing_trigger_ids", "onlandingtriggerids")]
            IReadOnlyList<int> landingTriggerIds = null)
        {
            Height = height;
            DurationMs = durationMs;
            Priority = priority;
            ApplyToCaster = applyToCaster;
            MotionGroupId = motionGroupId;
            Continuous = continuous;
            LandingTriggerIds = landingTriggerIds ?? Array.Empty<int>();
        }

        public static JumpArgs Default => new JumpArgs(0f, 0f, 10, true, 0, MobaMotionContinuousSettings.Empty, Array.Empty<int>());
    }
}

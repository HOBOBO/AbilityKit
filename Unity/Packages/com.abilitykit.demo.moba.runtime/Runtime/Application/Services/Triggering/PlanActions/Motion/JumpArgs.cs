using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 跳跃动作的强类型参数；直接构造时保留调用方提供的落地触发器列表。
    /// </summary>
    [GenerateMobaPlanActionSchema(TriggeringConstants.Actions.Jump, FactoryMethod = "CreateArgs",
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
            float height,
            float durationMs,
            int priority = 10,
            bool applyToCaster = true,
            int motionGroupId = 0,
            MobaMotionContinuousSettings continuous = default,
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

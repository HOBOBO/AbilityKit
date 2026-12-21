using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 声明拉拽动作的参数构造、目标读取方式和距离缩放校验。
    /// </summary>
    public sealed partial class PullSchema
    {
        internal const string DurationMsName = "duration_ms";
        internal const string OriginSourceName = "origin_source";
        internal const string DirectionModeName = "direction_mode";
        internal const string TargetDistanceName = "target_distance";
        internal const string DistanceScaleReferenceName = "distance_scale_reference";
        internal const string DistanceScaleNearName = "distance_scale_near";
        internal const string DistanceScaleFarName = "distance_scale_far";
        internal const string PriorityName = "priority";
        internal const string MotionGroupIdName = "motion_group_id";

        private static PullArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "speed")] float speed,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, DurationMsName, "duration", "durationms")] float durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, DirectionModeName, "directionmode", "dir_mode")] int directionMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, TargetDistanceName, "targetdistance")] float targetDistance,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 12, false, PriorityName)] int priority,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, MotionGroupIdName, "motiongroupid", "motion_group", "motiongroup", "group_id", "groupid")] int motionGroupId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "continuous", ReaderType = typeof(MobaMotionContinuousSchemaReader), ReaderMethod = nameof(MobaMotionContinuousSchemaReader.Read))]
            MobaMotionContinuousSettings continuous,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, DistanceScaleReferenceName)] float distanceScaleReference,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, DistanceScaleNearName)] float distanceScaleNear,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, DistanceScaleFarName)] float distanceScaleFar,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)MobaMotionOriginSource.CasterPosition, false, OriginSourceName, AuthoringNumericEnum = true)] MobaMotionOriginSource originSource)
            => new PullArgs(speed, durationMs, directionMode, targetDistance, priority, motionGroupId, continuous, targetRequest,
                distanceScaleReference, distanceScaleNear, distanceScaleFar, originSource);

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            double reference = 0, near = 1, far = 1;
            var referenceIsConstant = true;
            foreach (var arg in args)
            {
                if (arg.Key == OriginSourceName && arg.Value.Kind == ActionArgKind.NumericValue && arg.Value.Ref.Kind == ENumericValueRefKind.Const)
                {
                    var origin = arg.Value.Ref.ConstValue;
                    if (origin != 0 && origin != 1 && origin != 2)
                    { error = "origin_source must be CasterPosition (0), FrozenAimPosition (1), or ContextPoint (2)."; return false; }
                }
                if (arg.Key != DistanceScaleReferenceName && arg.Key != DistanceScaleNearName && arg.Key != DistanceScaleFarName) continue;
                var constant = arg.Value.Kind == ActionArgKind.NumericValue && arg.Value.Ref.Kind == ENumericValueRefKind.Const;
                if (arg.Key == DistanceScaleReferenceName) referenceIsConstant = constant;
                if (!constant) continue;
                var value = arg.Value.Ref.ConstValue;
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > float.MaxValue)
                { error = "Distance scaling arguments must be finite nonnegative floats."; return false; }
                if (arg.Key == DistanceScaleReferenceName) reference = value;
                else if (arg.Key == DistanceScaleNearName) near = value;
                else far = value;
            }
            if (referenceIsConstant && reference == 0 && (near != 1 || far != 1))
            { error = "Distance scaling endpoints require a positive reference distance."; return false; }
            error = null;
            return true;
        }
    }
}

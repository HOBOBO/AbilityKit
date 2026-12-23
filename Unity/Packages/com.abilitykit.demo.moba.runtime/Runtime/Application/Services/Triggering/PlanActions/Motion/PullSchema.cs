using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 保留拉拽动作的规范字段名和距离缩放领域校验。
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

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            double reference = 0, near = 1, far = 1;
            var referenceIsConstant = true;
            foreach (var arg in args)
            {
                if (arg.Key == OriginSourceName && arg.Value.Kind == ActionArgKind.NumericValue && arg.Value.Ref.Kind == ENumericValueRefKind.Const)
                {
                    var origin = arg.Value.Ref.ConstValue;
                    if (!IsInFiniteRange(origin, 0d, 2d, integral: true))
                    { error = "origin_source must be CasterPosition (0), FrozenAimPosition (1), or ContextPoint (2)."; return false; }
                }
                if (arg.Key != DistanceScaleReferenceName && arg.Key != DistanceScaleNearName && arg.Key != DistanceScaleFarName) continue;
                var constant = arg.Value.Kind == ActionArgKind.NumericValue && arg.Value.Ref.Kind == ENumericValueRefKind.Const;
                if (arg.Key == DistanceScaleReferenceName) referenceIsConstant = constant;
                if (!constant) continue;
                var value = arg.Value.Ref.ConstValue;
                if (!IsInFiniteRange(value, 0d, float.MaxValue))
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

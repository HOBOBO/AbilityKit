using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 区域参数的共享读取和字段组存在性契约，不依赖具体动作 Schema。
    /// </summary>
    internal abstract class MobaAreaSchemaReader : MobaPlanActionSchemaBase<object>
    {
        internal const string ClaimMaskName = "claim_unit_sub_type_mask";
        private const string ClaimMaskError = "claim_unit_sub_type_mask must be an integer selecting only defined UnitSubType bits.";
        private const string InitialWidth = "initial_width";
        private const string InitialLength = "initial_length";
        private const string GrowthFrames = "rectangle_growth_frames";
        private const string RotationYaw = "rotation_yaw_deg";
        private const string RotationFrames = "rotation_frames";

        private static readonly string[] RectangleGrowthKeys = { InitialWidth, InitialLength, GrowthFrames };
        private static readonly string[] RotationSweepKeys = { RotationYaw, RotationFrames };

        /// <summary>
        /// 检测矩形扩张组的任意完整键，与读取及不支持该组的动作共用。
        /// </summary>
        internal static bool HasRectangleGrowth(Dictionary<string, ActionArgValue> namedArgs)
            => HasAnyNamedKey(namedArgs, RectangleGrowthKeys);

        /// <summary>
        /// 检测旋转扫掠组的任意完整键，与读取及不支持该组的动作共用。
        /// </summary>
        internal static bool HasRotationSweep(Dictionary<string, ActionArgValue> namedArgs)
            => HasAnyNamedKey(namedArgs, RotationSweepKeys);

        [MobaPlanActionAuthoringField(InitialWidth, MobaPlanActionArgKind.Float)]
        [MobaPlanActionAuthoringField(InitialLength, MobaPlanActionArgKind.Float)]
        [MobaPlanActionAuthoringField(GrowthFrames, MobaPlanActionArgKind.Int)]
        internal static AreaRectangleGrowth ReadRectangleGrowth(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, int shapeKind, float width, float length)
        {
            var rectangleGrowth = default(AreaRectangleGrowth);
            if (HasRectangleGrowth(namedArgs))
            {
                if (!TryReadNumber(namedArgs, ctx, out var initialWidth, InitialWidth) ||
                    !TryReadNumber(namedArgs, ctx, out var initialLength, InitialLength) ||
                    !TryReadNumber(namedArgs, ctx, out var growthFrames, GrowthFrames) ||
                    !(growthFrames > 0 && growthFrames <= int.MaxValue && Math.Truncate(growthFrames) == growthFrames))
                    throw new ArgumentException("Rectangle growth requires initial_width, initial_length and positive integer rectangle_growth_frames.");
                rectangleGrowth = new AreaRectangleGrowth((float)initialWidth, (float)initialLength, (int)growthFrames);
                if (!rectangleGrowth.IsSupported((OverlapShapeKind)shapeKind, width, length, boundarySweep: false))
                    throw new ArgumentException("Rectangle growth requires a rectangle with explicit positive width and length and non-shrinking dimensions.");
            }
            return rectangleGrowth;
        }

        [MobaPlanActionAuthoringField(RotationYaw, MobaPlanActionArgKind.Float)]
        [MobaPlanActionAuthoringField(RotationFrames, MobaPlanActionArgKind.Int)]
        internal static AreaRotationSweep ReadRotationSweep(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, int shapeKind, float width, float length, bool anchorAtOrigin, AreaRectangleGrowth rectangleGrowth)
        {
            var rotationSweep = default(AreaRotationSweep);
            if (HasRotationSweep(namedArgs))
            {
                if (!TryReadNumber(namedArgs, ctx, out var yaw, RotationYaw) || !(Math.Abs(yaw) > 0 && Math.Abs(yaw) <= 360) ||
                    !TryReadNumber(namedArgs, ctx, out var steps, RotationFrames) ||
                    !(steps > 0 && steps <= int.MaxValue && Math.Truncate(steps) == steps))
                    throw new ArgumentException("Rotation sweep requires nonzero rotation_yaw_deg within ±360 and positive integer rotation_frames.");
                rotationSweep = new AreaRotationSweep((float)yaw, (int)steps);
                if (!rotationSweep.IsSupported((OverlapShapeKind)shapeKind, width, length, anchorAtOrigin, false, in rectangleGrowth))
                    throw new ArgumentException("Rotation sweep requires an endpoint-anchored rectangle with explicit positive width and length and no growth.");
            }
            return rotationSweep;
        }

        internal static int ReadClaimMask(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var claimMask = 0d;
            if (namedArgs.ContainsKey(ClaimMaskName) &&
                (!TryReadNumber(namedArgs, ctx, out claimMask, ClaimMaskName) ||
                 !MobaAreaClaimQualification.IsValidMask(claimMask)))
                throw new ArgumentException(ClaimMaskError);
            return (int)claimMask;
        }

        internal static bool ValidateClaimMask(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            foreach (var pair in args)
                if (pair.Key == ClaimMaskName &&
                    (pair.Value.Kind != ActionArgKind.NumericValue ||
                     pair.Value.Ref.Kind == ENumericValueRefKind.Const &&
                     !MobaAreaClaimQualification.IsValidMask(pair.Value.Ref.ConstValue)))
                {
                    error = ClaimMaskError;
                    return false;
                }
            error = null;
            return true;
        }
    }
}

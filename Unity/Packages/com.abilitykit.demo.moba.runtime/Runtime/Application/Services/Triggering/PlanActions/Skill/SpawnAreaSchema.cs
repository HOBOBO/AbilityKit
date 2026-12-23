using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed partial class SpawnAreaSchema
    {
        /// <summary>
        /// 按配置读取顺序声明参数，显式映射到顺序不同的公开构造签名。
        /// </summary>
        private static SpawnAreaArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "area_id", "areaid", "aoe_id", "aoeid", "id", AuthoringRequired = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.AreaSemanticId)] int areaId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "position_mode", "positionmode", "position")] int positionMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "radius", "radius_override", "radiusoverride")] float radiusOverride,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_frames", "durationframes", "lifetime_frames", "lifetimeframes")] int durationFrames,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_ms", "durationms", "lifetime_ms", "lifetimems")] int durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "stay_interval_frames", "stayintervalframes", "stay_frames", "stayframes")] int stayIntervalFrames,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "collision_layer_mask", "collisionlayermask", "layer_mask", "layermask")] int collisionLayerMaskOverride,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "offset_x", "offsetx", "x")] float offsetX,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "offset_y", "offsety", "y")] float offsetY,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "offset_z", "offsetz", "z")] float offsetZ,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "direction_offset", "directionoffset", "forward_offset", "forwardoffset")] float directionOffset,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "lateral_offset", "lateraloffset")] float lateralOffset,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "forward_yaw_deg", ReaderMethod = nameof(ReadForwardYaw))] float forwardYawDeg,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "shape_kind", "shapekind", "shape")] int shapeKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "half_angle_deg", "halfangledeg", "sector_half_angle")] float halfAngleDeg,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "width", "shape_width")] float width,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "length", "shape_length")] float length,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "rectangle_growth", ReaderType = typeof(MobaAreaSchemaReader), ReaderMethod = nameof(MobaAreaSchemaReader.ReadRectangleGrowth), ReaderInputs = new[] { "shapeKind", "width", "length" })]
            AreaRectangleGrowth rectangleGrowth,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "initial_radius", "initialradius")] float initialRadius,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "radius_growth_per_frame", "radiusgrowthperframe", "growth_per_frame")] float radiusGrowthPerFrame,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "inner_radius", "innerradius", "ring_inner_radius", AuthoringHidden = true)] float innerRadius,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 1, false, "anchor_at_origin", "anchoratorigin", "front_anchor")] bool anchorAtOrigin,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "rotation_sweep", ReaderType = typeof(MobaAreaSchemaReader), ReaderMethod = nameof(MobaAreaSchemaReader.ReadRotationSweep), ReaderInputs = new[] { "shapeKind", "width", "length", "anchorAtOrigin", "rectangleGrowth" })]
            AreaRotationSweep rotationSweep,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "area_group_key", "areagroupkey", "group_key", "groupkey")] int groupKey,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 0, false, "claim_targets_within_group", "claimtargetswithingroup", "group_target_claim")] bool claimTargetsWithinGroup,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, MobaAreaSchemaReader.ClaimMaskName, ReaderType = typeof(MobaAreaSchemaReader), ReaderMethod = nameof(MobaAreaSchemaReader.ReadClaimMask))] int claimMask,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "has_target_request", ReaderType = typeof(MobaActionTargetSchemaReader), ReaderMethod = nameof(MobaActionTargetSchemaReader.HasExplicitRequest))] bool hasTargetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 0, false, "capture_cast_frame", ReaderMethod = nameof(ReadCaptureCastFrame), ReaderInputs = new[] { "hasTargetRequest" })] bool captureCastFrame,
            [MobaPlanActionArg(MobaPlanActionArgKind.ConstantBool, 0, false, "replace_event_area", ReaderMethod = nameof(ReadReplaceEventArea), ReaderInputs = new[] { "hasTargetRequest" })] bool replaceEventArea,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false, ReaderType = typeof(MobaActionTargetSchemaReader), ReaderMethod = nameof(MobaActionTargetSchemaReader.ReadOptional), ReaderInputs = new[] { "hasTargetRequest" })] MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result", "result_id", "area_result")] BlackboardWriteTarget resultTarget,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result_count", "spawn_count")] BlackboardWriteTarget resultCountTarget)
        {
            return new SpawnAreaArgs(areaId, positionMode, radiusOverride, durationFrames, durationMs, stayIntervalFrames, collisionLayerMaskOverride, offsetX, offsetY, offsetZ,
                directionOffset: directionOffset, lateralOffset: lateralOffset, forwardYawDeg: forwardYawDeg,
                shapeKind: shapeKind, halfAngleDeg: halfAngleDeg, width: width, length: length, rectangleGrowth: rectangleGrowth,
                initialRadius: initialRadius, radiusGrowthPerFrame: radiusGrowthPerFrame, innerRadius: innerRadius,
                anchorAtOrigin: anchorAtOrigin, rotationSweep: rotationSweep, groupKey: groupKey,
                claimTargetsWithinGroup: claimTargetsWithinGroup, claimUnitSubTypeMask: claimMask,
                hasTargetRequest: hasTargetRequest, captureCastFrame: captureCastFrame, replaceEventArea: replaceEventArea,
                targetRequest: targetRequest, resultTarget: resultTarget, resultCountTarget: resultCountTarget);
        }

        private static float ReadForwardYaw(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var forwardYawDeg = ReadFloat(namedArgs, ctx, 0f, "forward_yaw_deg");
            if (float.IsNaN(forwardYawDeg) || float.IsInfinity(forwardYawDeg))
                throw new ArgumentException("forward_yaw_deg must be finite.");
            return forwardYawDeg;
        }

        private static bool ReadCaptureCastFrame(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, bool hasTargetRequest)
        {
            var captureCastFrame = ReadBoolNonZero(namedArgs, ctx, false, "capture_cast_frame");
            if (captureCastFrame && hasTargetRequest)
                throw new ArgumentException("capture_cast_frame requires a single position, without a target request.");
            return captureCastFrame;
        }

        private static bool ReadReplaceEventArea(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, bool hasTargetRequest)
        {
            var replaceEventArea = false;
            if (namedArgs.TryGetValue("replace_event_area", out var replaceArgument) &&
                !TryReadReplaceOption(in replaceArgument, out replaceEventArea))
                throw new ArgumentException("replace_event_area requires a Boolean constant.");
            if (replaceEventArea && hasTargetRequest)
                throw new ArgumentException("replace_event_area requires a single position, without a target request.");
            return replaceEventArea;
        }

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            foreach (var pair in args)
            {
                if (pair.Key != "replace_event_area") continue;
                var option = pair.Value;
                if (!TryReadReplaceOption(in option, out var replaceEventArea))
                {
                    error = "replace_event_area requires a Boolean constant.";
                    return false;
                }
                if (replaceEventArea)
                {
                    var arguments = new Dictionary<string, ActionArgValue>(StringComparer.Ordinal);
                    foreach (var argument in args) arguments[argument.Key] = argument.Value;
                    if (MobaActionTargetSchemaReader.HasExplicitRequest(arguments))
                    {
                        error = "replace_event_area requires a single position, without a target request.";
                        return false;
                    }
                }
                break;
            }
            error = null;
            return true;
        }

        private static bool TryReadReplaceOption(in ActionArgValue argument, out bool enabled)
        {
            enabled = argument.BooleanValue;
            if (argument.Kind == ActionArgKind.BooleanValue) return true;
            if (argument.Kind != ActionArgKind.NumericValue || argument.Ref.Kind != ENumericValueRefKind.Const ||
                (argument.Ref.ConstValue != 0d && argument.Ref.ConstValue != 1d)) return false;
            enabled = argument.Ref.ConstValue == 1d;
            return true;
        }
    }
}

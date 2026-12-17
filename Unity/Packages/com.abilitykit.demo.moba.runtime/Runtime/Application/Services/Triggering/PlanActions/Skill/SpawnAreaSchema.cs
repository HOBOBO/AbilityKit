using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed class SpawnAreaSchema : MobaPlanActionSchemaBase<SpawnAreaArgs>
    {
        public static readonly SpawnAreaSchema Instance = new SpawnAreaSchema();

        protected override string ActionName => TriggeringConstants.Actions.SpawnArea;

        public override SpawnAreaArgs ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            var areaId = ReadInt(namedArgs, ctx, 0, "area_id", "areaid", "aoe_id", "aoeid", "id");
            var positionMode = ReadInt(namedArgs, ctx, 0, "position_mode", "positionmode", "position");
            var radiusOverride = ReadFloat(namedArgs, ctx, 0f, "radius", "radius_override", "radiusoverride");
            var durationFrames = ReadInt(namedArgs, ctx, 0, "duration_frames", "durationframes", "lifetime_frames", "lifetimeframes");
            var durationMs = ReadInt(namedArgs, ctx, 0, "duration_ms", "durationms", "lifetime_ms", "lifetimems");
            var stayIntervalFrames = ReadInt(namedArgs, ctx, 0, "stay_interval_frames", "stayintervalframes", "stay_frames", "stayframes");
            var collisionLayerMaskOverride = ReadInt(namedArgs, ctx, 0, "collision_layer_mask", "collisionlayermask", "layer_mask", "layermask");
            var offsetX = ReadFloat(namedArgs, ctx, 0f, "offset_x", "offsetx", "x");
            var offsetY = ReadFloat(namedArgs, ctx, 0f, "offset_y", "offsety", "y");
            var offsetZ = ReadFloat(namedArgs, ctx, 0f, "offset_z", "offsetz", "z");
            var directionOffset = ReadFloat(namedArgs, ctx, 0f, "direction_offset", "directionoffset", "forward_offset", "forwardoffset");
            var lateralOffset = ReadFloat(namedArgs, ctx, 0f, "lateral_offset", "lateraloffset");
            var forwardYawDeg = ReadFloat(namedArgs, ctx, 0f, "forward_yaw_deg");
            if (float.IsNaN(forwardYawDeg) || float.IsInfinity(forwardYawDeg))
                throw new ArgumentException("forward_yaw_deg must be finite.");
            var shapeKind = ReadInt(namedArgs, ctx, 0, "shape_kind", "shapekind", "shape");
            var halfAngleDeg = ReadFloat(namedArgs, ctx, 0f, "half_angle_deg", "halfangledeg", "sector_half_angle");
            var width = ReadFloat(namedArgs, ctx, 0f, "width", "shape_width");
            var length = ReadFloat(namedArgs, ctx, 0f, "length", "shape_length");
            var rectangleGrowth = default(AreaRectangleGrowth);
            if (namedArgs.ContainsKey("initial_width") || namedArgs.ContainsKey("initial_length") || namedArgs.ContainsKey("rectangle_growth_frames"))
            {
                if (!TryReadNumber(namedArgs, ctx, out var initialWidth, "initial_width") ||
                    !TryReadNumber(namedArgs, ctx, out var initialLength, "initial_length") ||
                    !TryReadNumber(namedArgs, ctx, out var growthFrames, "rectangle_growth_frames") ||
                    !(growthFrames > 0 && growthFrames <= int.MaxValue && Math.Truncate(growthFrames) == growthFrames))
                    throw new ArgumentException("Rectangle growth requires initial_width, initial_length and positive integer rectangle_growth_frames.");
                rectangleGrowth = new AreaRectangleGrowth((float)initialWidth, (float)initialLength, (int)growthFrames);
                if (!rectangleGrowth.IsSupported((OverlapShapeKind)shapeKind, width, length, boundarySweep: false))
                    throw new ArgumentException("Rectangle growth requires a rectangle with explicit positive width and length and non-shrinking dimensions.");
            }
            var initialRadius = ReadFloat(namedArgs, ctx, 0f, "initial_radius", "initialradius");
            var radiusGrowthPerFrame = ReadFloat(namedArgs, ctx, 0f, "radius_growth_per_frame", "radiusgrowthperframe", "growth_per_frame");
            var innerRadius = ReadFloat(namedArgs, ctx, 0f, "inner_radius", "innerradius", "ring_inner_radius");
            var anchorAtOrigin = ReadBoolNonZero(namedArgs, ctx, true, "anchor_at_origin", "anchoratorigin", "front_anchor");
            var rotationSweep = default(AreaRotationSweep);
            if (namedArgs.ContainsKey("rotation_yaw_deg") || namedArgs.ContainsKey("rotation_frames"))
            {
                if (!TryReadNumber(namedArgs, ctx, out var yaw, "rotation_yaw_deg") || !(Math.Abs(yaw) > 0 && Math.Abs(yaw) <= 360) ||
                    !TryReadNumber(namedArgs, ctx, out var steps, "rotation_frames") ||
                    !(steps > 0 && steps <= int.MaxValue && Math.Truncate(steps) == steps))
                    throw new ArgumentException("Rotation sweep requires nonzero rotation_yaw_deg within ±360 and positive integer rotation_frames.");
                rotationSweep = new AreaRotationSweep((float)yaw, (int)steps);
                if (!rotationSweep.IsSupported((OverlapShapeKind)shapeKind, width, length, anchorAtOrigin, false, in rectangleGrowth))
                    throw new ArgumentException("Rotation sweep requires an endpoint-anchored rectangle with explicit positive width and length and no growth.");
            }
            var groupKey = ReadInt(namedArgs, ctx, 0, "area_group_key", "areagroupkey", "group_key", "groupkey");
            var claimTargetsWithinGroup = ReadBoolNonZero(namedArgs, ctx, false, "claim_targets_within_group", "claimtargetswithingroup", "group_target_claim");
            var claimMask = 0d;
            if (namedArgs.ContainsKey("claim_unit_sub_type_mask") &&
                (!TryReadNumber(namedArgs, ctx, out claimMask, "claim_unit_sub_type_mask") ||
                 !MobaAreaClaimQualification.IsValidMask(claimMask)))
                throw new ArgumentException("claim_unit_sub_type_mask must be an integer selecting only defined UnitSubType bits.");
            var hasTargetRequest = HasExplicitTargetRequest(namedArgs);
            var captureCastFrame = ReadBoolNonZero(namedArgs, ctx, false, "capture_cast_frame");
            if (captureCastFrame && hasTargetRequest)
                throw new ArgumentException("capture_cast_frame requires a single position, without a target request.");
            var replaceEventArea = false;
            if (namedArgs.TryGetValue("replace_event_area", out var replaceArgument) &&
                !TryReadReplaceOption(in replaceArgument, out replaceEventArea))
                throw new ArgumentException("replace_event_area requires a Boolean constant.");
            if (replaceEventArea && hasTargetRequest)
                throw new ArgumentException("replace_event_area requires a single position, without a target request.");
            var targetRequest = hasTargetRequest ? MobaActionTargetSchemaReader.Read(namedArgs, ctx) : default;
            TryReadBlackboardTarget(namedArgs, out var resultTarget, "result", "result_id", "area_result");
            TryReadBlackboardTarget(namedArgs, out var resultCountTarget, "result_count", "spawn_count");
            return new SpawnAreaArgs(areaId, positionMode, radiusOverride, durationFrames, durationMs, stayIntervalFrames, collisionLayerMaskOverride, offsetX, offsetY, offsetZ,
                shapeKind, halfAngleDeg, width, length, initialRadius, radiusGrowthPerFrame, anchorAtOrigin,
                groupKey, claimTargetsWithinGroup,
                hasTargetRequest, targetRequest, resultTarget, resultCountTarget, directionOffset, lateralOffset, innerRadius, forwardYawDeg, captureCastFrame, (int)claimMask, replaceEventArea, rectangleGrowth, rotationSweep);
        }

        private static bool HasExplicitTargetRequest(Dictionary<string, ActionArgValue> namedArgs)
        {
            if (namedArgs == null || namedArgs.Count == 0) return false;
            return HasAny(namedArgs,
                "target_query_id", "targetqueryid",
                "query_template_id", "querytemplateid",
                "target_query_template_id", "targetquerytemplateid",
                "target_actor_id", "targetactorid",
                "target_payload_actor_id", "targetpayloadactorid",
                "target_self", "targetself",
                "target_mode", "targetmode",
                "target_source", "targetsource",
                "target_source_code", "targetsourcecode",
                "target_source_param", "targetsourceparam",
                "target_filter", "targetfilter",
                "target_filter_code", "targetfiltercode",
                "target_filter_param", "targetfilterparam",
                "target_radius", "targetradius",
                "target_half_angle_deg", "targethalfangledeg",
                "target_order", "targetorder",
                "target_order_code", "targetordercode",
                "target_order_param", "targetorderparam",
                "target_select", "targetselect",
                "target_select_code", "targetselectcode",
                "target_max_count", "targetmaxcount",
                "max_count", "maxcount");
        }

        private static bool HasAny(Dictionary<string, ActionArgValue> namedArgs, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                if (namedArgs.ContainsKey(keys[i])) return true;
            }

            return false;
        }

        public override bool TryValidateArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            if (!ValidateClaimMask(args, out error)) return false;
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
                    if (HasExplicitTargetRequest(arguments))
                    {
                        error = "replace_event_area requires a single position, without a target request.";
                        return false;
                    }
                }
                break;
            }
            return RequireAny(args, "area_id", out error, "area_id", "areaid", "aoe_id", "aoeid", "id");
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

        internal static bool ValidateClaimMask(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            foreach (var pair in args)
                if (pair.Key == "claim_unit_sub_type_mask" &&
                    (pair.Value.Kind != ActionArgKind.NumericValue ||
                     pair.Value.Ref.Kind == ENumericValueRefKind.Const &&
                     !MobaAreaClaimQualification.IsValidMask(pair.Value.Ref.ConstValue)))
                {
                    error = "claim_unit_sub_type_mask must be an integer selecting only defined UnitSubType bits.";
                    return false;
                }
            error = null;
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public partial class SpawnAreaBatchSchema
    {
        /// <summary>
        /// 按共用的读取顺序组装布局参数；作者化必填差异不影响此工厂。
        /// </summary>
        private static SpawnAreaBatchArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "area_id", "areaid", "aoe_id", "aoeid", "id", AuthoringRequired = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.AreaSemanticId)] int areaId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "position_mode", "positionmode", "position")] int positionMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "radius", "radius_override", "radiusoverride")] float radius,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_frames", "durationframes", "lifetime_frames", "lifetimeframes")] int durationFrames,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_ms", "durationms", "lifetime_ms", "lifetimems")] int durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "stay_interval_frames", "stayintervalframes", "stay_frames", "stayframes")] int intervalFrames,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "collision_layer_mask", "collisionlayermask", "layer_mask", "layermask")] int collisionMask,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "offset_x", "offsetx", "x")] float offsetX,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "offset_y", "offsety", "y")] float offsetY,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "offset_z", "offsetz", "z")] float offsetZ,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "direction_offset", "directionoffset", "forward_offset", "forwardoffset")] float directionOffset,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "lateral_offset", "lateraloffset")] float lateralOffset,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 2, false, "shape_kind", "shapekind", "shape")] int shapeKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "width", "shape_width")] float width,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "length", "shape_length")] float length,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "initial_radius", "initialradius", ReaderMethod = nameof(ReadInitialRadius))] float initialRadius,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "radius_growth_per_frame", "radiusgrowthperframe", "growth_per_frame")] float growth,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 0, false, "anchor_at_origin", "anchoratorigin", "front_anchor")] bool anchor,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "area_group_key", "areagroupkey", "group_key", "groupkey")] int groupKey,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 0, false, "claim_targets_within_group", "claimtargetswithingroup", "group_target_claim")] bool claim,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, MobaAreaSchemaReader.ClaimMaskName, ReaderType = typeof(MobaAreaSchemaReader), ReaderMethod = nameof(MobaAreaSchemaReader.ReadClaimMask))] int claimMask,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "pattern_kind", "patternkind", "layout_kind", "layoutkind")] int patternKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "pattern_count", "patterncount", "count", AuthoringRequired = true)] int count,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "pattern_apothem", "patternapothem", "apothem", AuthoringRequired = true)] float apothem,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "pattern_start_angle_deg", "patternstartangledeg", "start_angle_deg")] float startAngle,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "pattern_angle_step_deg", "patternanglestepdeg", "angle_step_deg")] float angleStep,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "pattern_edge_width", "patternedgewidth", "edge_width", AuthoringRequired = true)] float edgeWidth,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "pattern_edge_length", "patternedgelength", "edge_length")] float edgeLength,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "has_target_request", ReaderType = typeof(MobaActionTargetSchemaReader), ReaderMethod = nameof(MobaActionTargetSchemaReader.HasExplicitRequest))] bool hasTargetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false, ReaderType = typeof(MobaActionTargetSchemaReader), ReaderMethod = nameof(MobaActionTargetSchemaReader.ReadOptional), ReaderInputs = new[] { "hasTargetRequest" })] MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result", "result_id", "area_result")] BlackboardWriteTarget resultTarget,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result_count", "spawn_count")] BlackboardWriteTarget resultCountTarget)
        {
            return new SpawnAreaBatchArgs(areaId, positionMode, radius, durationFrames, durationMs,
                intervalFrames, collisionMask, offsetX, offsetY, offsetZ, directionOffset, lateralOffset,
                shapeKind, width, length, initialRadius, growth, anchor, groupKey, claim,
                claimUnitSubTypeMask: claimMask, patternKind: patternKind, patternCount: count, patternApothem: apothem,
                patternStartAngleDeg: startAngle, patternAngleStepDeg: angleStep,
                patternEdgeWidth: edgeWidth, patternEdgeLength: edgeLength, hasTargetRequest: hasTargetRequest,
                targetRequest: targetRequest, resultTarget: resultTarget, resultCountTarget: resultCountTarget);
        }

        private static float ReadInitialRadius(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            if (MobaAreaSchemaReader.HasRectangleGrowth(namedArgs))
                throw new ArgumentException("Rectangle growth is only supported by spawn_area.");
            if (MobaAreaSchemaReader.HasRotationSweep(namedArgs))
                throw new ArgumentException("Rotation sweep is only supported by spawn_area.");
            return ReadFloat(namedArgs, ctx, 0f, ArgumentAliases.initialRadius);
        }

    }

    public sealed partial class SpawnAreaPatternSchema : SpawnAreaBatchSchema { }
}

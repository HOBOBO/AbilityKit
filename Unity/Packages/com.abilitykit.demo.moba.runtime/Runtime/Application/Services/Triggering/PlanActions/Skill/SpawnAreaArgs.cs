using AbilityKit.Triggering.Runtime.Plan;

using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Services.Area;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [MobaPlanActionTraceCandidate(MobaExecutionKind.AreaSpawn, "area_id")]
    [GenerateMobaPlanActionSchema("spawn_area", AuthoringDisplayName = "生成区域", AuthoringCategory = "Action/Area", FactoryMethod = "CreateArgs", AdditionalValidation = true,
        PresenceAfterAdditionalValidation = true,
        AuthoringDisplayAfter = "area_id", AuthoringDisplayFields = new[] { "replace_event_area", "forward_yaw_deg", "capture_cast_frame", "position_mode", "radius", "duration_frames", "duration_ms", "stay_interval_frames", "collision_layer_mask", "offset_x", "offset_y", "offset_z", "direction_offset", "lateral_offset", "shape_kind", "half_angle_deg", "width", "length", "initial_width", "initial_length", "rectangle_growth_frames", "rotation_yaw_deg", "rotation_frames", "initial_radius", "radius_growth_per_frame", "anchor_at_origin", "area_group_key", "claim_targets_within_group", "claim_unit_sub_type_mask", "result", "result_count", "target" })]
    [MobaPlanActionConstantRange(MobaAreaSchemaReader.ClaimMaskName, 0, MobaAreaClaimQualification.DefinedMask, MobaAreaSchemaReader.ClaimMaskError,
        Integral = true, Match = MobaPlanActionPresenceMatch.OrdinalKeys, AllowNumericReferences = true)]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "area_id" }, "area_id")]
    public readonly struct SpawnAreaArgs
    {
        public readonly int AreaId;
        public readonly int PositionMode;
        public readonly float RadiusOverride;
        public readonly int DurationFrames;
        public readonly int DurationMs;
        public readonly int StayIntervalFrames;
        public readonly int CollisionLayerMaskOverride;
        public readonly float OffsetX;
        public readonly float OffsetY;
        public readonly float OffsetZ;
        public readonly float DirectionOffset;
        public readonly float LateralOffset;
        public readonly float ForwardYawDeg;
        public readonly bool CaptureCastFrame;
        public readonly bool ReplaceEventArea;
        public readonly int ShapeKind;
        public readonly float HalfAngleDeg;
        public readonly float Width;
        public readonly float Length;
        public readonly float InitialRadius;
        public readonly float RadiusGrowthPerFrame;
        public readonly AreaRectangleGrowth RectangleGrowth;
        /// <summary>
        /// 矩形绕近端支点的旋转扫掠配置。
        /// </summary>
        public readonly AreaRotationSweep RotationSweep;
        public readonly float InnerRadius;
        public readonly bool AnchorAtOrigin;
        public readonly int GroupKey;
        public readonly bool ClaimTargetsWithinGroup;
        public readonly int ClaimUnitSubTypeMask;
        public readonly bool HasTargetRequest;
        public readonly MobaActionTargetRequest TargetRequest;
        public readonly BlackboardWriteTarget ResultTarget;
        public readonly BlackboardWriteTarget ResultCountTarget;

        public SpawnAreaArgs(
            int areaId,
            int positionMode,
            float radiusOverride,
            int durationFrames,
            int durationMs,
            int stayIntervalFrames,
            int collisionLayerMaskOverride,
            float offsetX,
            float offsetY,
            float offsetZ,
            int shapeKind = 0,
            float halfAngleDeg = 0f,
            float width = 0f,
            float length = 0f,
            float initialRadius = 0f,
            float radiusGrowthPerFrame = 0f,
            bool anchorAtOrigin = true,
            int groupKey = 0,
            bool claimTargetsWithinGroup = false,
            bool hasTargetRequest = false,
            MobaActionTargetRequest targetRequest = default,
            BlackboardWriteTarget resultTarget = default,
            BlackboardWriteTarget resultCountTarget = default,
            float directionOffset = 0f,
            float lateralOffset = 0f,
            float innerRadius = 0f,
            float forwardYawDeg = 0f,
            bool captureCastFrame = false,
            int claimUnitSubTypeMask = 0,
            bool replaceEventArea = false,
            AreaRectangleGrowth rectangleGrowth = default,
            AreaRotationSweep rotationSweep = default)
        {
            AreaId = areaId;
            PositionMode = positionMode;
            RadiusOverride = radiusOverride;
            DurationFrames = durationFrames;
            DurationMs = durationMs;
            StayIntervalFrames = stayIntervalFrames;
            CollisionLayerMaskOverride = collisionLayerMaskOverride;
            OffsetX = offsetX;
            OffsetY = offsetY;
            OffsetZ = offsetZ;
            DirectionOffset = directionOffset;
            LateralOffset = lateralOffset;
            ForwardYawDeg = forwardYawDeg;
            CaptureCastFrame = captureCastFrame;
            ReplaceEventArea = replaceEventArea;
            ShapeKind = shapeKind;
            HalfAngleDeg = halfAngleDeg;
            Width = width;
            Length = length;
            InitialRadius = initialRadius;
            RadiusGrowthPerFrame = radiusGrowthPerFrame;
            RectangleGrowth = rectangleGrowth;
            RotationSweep = rotationSweep;
            InnerRadius = innerRadius;
            AnchorAtOrigin = anchorAtOrigin;
            GroupKey = groupKey;
            ClaimTargetsWithinGroup = claimTargetsWithinGroup;
            ClaimUnitSubTypeMask = claimUnitSubTypeMask;
            HasTargetRequest = hasTargetRequest;
            TargetRequest = targetRequest;
            ResultTarget = resultTarget;
            ResultCountTarget = resultCountTarget;
        }

    }
}

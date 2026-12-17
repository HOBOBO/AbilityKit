using AbilityKit.Triggering.Runtime.Plan;

using AbilityKit.Combat.Projectile;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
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

using System;
using System.Buffers.Binary;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 矩形线性外扩的纯值配置；默认值代表固定尺寸。
    /// </summary>
    public readonly struct AreaRectangleGrowth
    {
        /// <summary>
        /// 第一次检测使用的完整宽度。
        /// </summary>
        public readonly float InitialWidth;

        /// <summary>
        /// 第一次检测使用的完整长度。
        /// </summary>
        public readonly float InitialLength;

        /// <summary>
        /// 从初始尺寸到最终尺寸所需的模拟步数，含未启用步；零代表禁用。
        /// </summary>
        public readonly int DurationFrames;

        /// <summary>
        /// 创建矩形增长配置，生成前须按最终尺寸和检测方式校验组合。
        /// </summary>
        public AreaRectangleGrowth(float initialWidth, float initialLength, int durationFrames)
        {
            InitialWidth = initialWidth;
            InitialLength = initialLength;
            DurationFrames = durationFrames;
        }

        /// <summary>
        /// 检查固定尺寸或非缩小的矩形外扩组合；外扩不能与跨帧扫掠合用。
        /// </summary>
        public bool IsSupported(OverlapShapeKind shape, float width, float length, bool boundarySweep)
        {
            if (DurationFrames == 0) return InitialWidth == 0f && InitialLength == 0f;
            return DurationFrames > 0 && shape == OverlapShapeKind.Rectangle && !boundarySweep &&
                !float.IsInfinity(width) && !float.IsInfinity(length) &&
                InitialWidth > 0f && InitialWidth <= width && InitialLength > 0f && InitialLength <= length &&
                (InitialWidth < width || InitialLength < length);
        }

        internal void Evaluate(float width, float length, int elapsedFrames, out float currentWidth, out float currentLength)
        {
            if (elapsedFrames >= DurationFrames)
            {
                currentWidth = width;
                currentLength = length;
                return;
            }

            var progress = (float)elapsedFrames / DurationFrames;
            currentWidth = InitialWidth + (width - InitialWidth) * progress;
            currentLength = InitialLength + (length - InitialLength) * progress;
        }
    }

    /// <summary>
    /// 固定尺寸矩形绕近端支点的地面旋转配置；默认值不旋转。
    /// </summary>
    public readonly struct AreaRotationSweep
    {
        /// <summary>
        /// 有符号总偏航角，正值将 +Z 转向 +X；绝对值不超过 360 度。
        /// </summary>
        public readonly float YawDegrees;

        /// <summary>
        /// 从首次启用检测到终点姿态的步数；零代表禁用。
        /// </summary>
        public readonly int DurationFrames;

        /// <summary>
        /// 创建可回滚的单次旋转配置。
        /// </summary>
        public AreaRotationSweep(float yawDegrees, int durationFrames)
        {
            YawDegrees = yawDegrees;
            DurationFrames = durationFrames;
        }

        /// <summary>
        /// 校验近端锚定的固定尺寸矩形；不与外扩或线性跨帧穿越合用。
        /// </summary>
        public bool IsSupported(OverlapShapeKind shape, float width, float length, bool anchorAtOrigin, bool boundarySweep, in AreaRectangleGrowth growth)
        {
            if (DurationFrames == 0) return YawDegrees == 0f;
            return DurationFrames > 0 && Math.Abs(YawDegrees) > 0f && Math.Abs(YawDegrees) <= 360f &&
                shape == OverlapShapeKind.Rectangle && anchorAtOrigin && !boundarySweep && growth.DurationFrames == 0 &&
                width > 0f && length > 0f && !float.IsInfinity(width) && !float.IsInfinity(length);
        }

        /// <summary>
        /// 将已启用的旧式旋转参数编码给已安装的端点旋转扩展。
        /// </summary>
        public AreaSweepDefinition ToDefinition() => ToDefinition(BitConverter.SingleToInt32Bits(YawDegrees), DurationFrames);

        internal static AreaSweepDefinition ToDefinition(int yawBits, int durationFrames)
        {
            Span<byte> payload = stackalloc byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(payload, yawBits);
            BinaryPrimitives.WriteInt32LittleEndian(payload.Slice(4), durationFrames);
            return new AreaSweepDefinition("abilitykit.area.endpoint-rotation", 1, payload);
        }
    }

    /// <summary>
    /// 描述区域初始几何、存续、跟随和进入资格，不包含运行中的重叠历史。
    /// </summary>
    public readonly struct AreaSpawnParams
    {
        /// <summary>
        /// 区域所属方标识；未指定正的跟随角色标识时也用作默认跟随目标。
        /// </summary>
        public readonly int OwnerId;
        /// <summary>
        /// 初始世界位置；矩形可将该位置用作起点或中心。
        /// </summary>
        public readonly Vec3 Center;
        /// <summary>
        /// 配置半径及扩张上限；未指定正的初始半径时也作为出生半径。
        /// </summary>
        public readonly float Radius;
        /// <summary>
        /// 环形内半径；构造时限制到零与配置外半径之间，实际生成时还受出生半径限制。
        /// </summary>
        public readonly float InnerRadius;

        /// <summary>
        /// 活动步进预算；等待启用也会扣减，步进开始时预算非正则进入自然到期流程。
        /// </summary>
        public readonly int LifetimeFrames;
        /// <summary>
        /// 区域重叠检测和跨帧扫掠所用的碰撞层掩码。
        /// </summary>
        public readonly int CollisionLayerMask;

        /// <summary>
        /// 停留通知的帧间隔；非正值关闭，启用时首次有效检测即可记录当前重叠项。
        /// </summary>
        public readonly int StayIntervalFrames;
        /// <summary>
        /// 重叠查询形状；非圆形必须具备形状重叠能力，不回退到球体重叠。
        /// </summary>
        public readonly OverlapShapeKind ShapeKind;
        /// <summary>
        /// 扇形或矩形的前向；世界生成时归一化，近零时使用默认前向。
        /// </summary>
        public readonly Vec3 Forward;
        /// <summary>
        /// 扇形半张角，单位为度。
        /// </summary>
        public readonly float HalfAngleDeg;
        /// <summary>
        /// 矩形沿横向的完整宽度。
        /// </summary>
        public readonly float Width;
        /// <summary>
        /// 矩形沿前向的完整长度。
        /// </summary>
        public readonly float Length;
        /// <summary>
        /// 矩形是否从指定位置沿前向延伸；为假时以该位置为中心。
        /// </summary>
        public readonly bool AnchorAtOrigin;
        /// <summary>
        /// 每次存续步进增加的外半径；生成时将负值修正为零，扩张不超过配置半径。
        /// </summary>
        public readonly float RadiusGrowthPerFrame;
        /// <summary>
        /// 出生时使用的外半径；非正值使用配置半径，正值也不能超过配置半径。
        /// </summary>
        public readonly float InitialRadius;
        /// <summary>
        /// 相对生成帧的检测启用延迟；非正值按零处理，但生成动作本身不执行检测。
        /// </summary>
        public readonly int ArmDelayFrames;
        /// <summary>
        /// 首次被业务接受的进入是否关闭后续进入资格；不会立即移除区域。
        /// </summary>
        public readonly bool ConsumeOnFirstEnter;
        /// <summary>
        /// 是否在启用后的步进中按目标位置加出生偏移更新区域位置；目标不可用时区域退场。
        /// </summary>
        public readonly bool FollowOwner;
        /// <summary>
        /// 跟随角色的标识；构造时未提供正值则使用所属方标识。
        /// </summary>
        public readonly int FollowActorId;
        /// <summary>
        /// 共享资格组所属的根上下文标识；启用分组时不得为零。
        /// </summary>
        public readonly long RootContextId;
        /// <summary>
        /// 根上下文内区分共享资格组的键；启用分组时必须为正。
        /// </summary>
        public readonly int GroupKey;
        /// <summary>
        /// 是否使用根上下文和分组键共享目标认领；同组不能重复接受已认领的目标角色。
        /// </summary>
        public readonly bool ClaimTargetsWithinGroup;
        /// <summary>
        /// 是否用相邻检测步的位置补报未被离散重叠捕获的完整穿越；要求矩形、形状重叠及碰撞体边界来源。
        /// </summary>
        public readonly bool BoundarySweep;

        /// <summary>
        /// 可选的矩形外扩配置；宽和长仍表示最终尺寸。
        /// </summary>
        public readonly AreaRectangleGrowth RectangleGrowth;

        /// <summary>
        /// 可选的旋转扫掠；生成位置用作近端支点，跟随只平移支点。
        /// </summary>
        public readonly AreaRotationSweep RotationSweep;

        /// <summary>
        /// 显式选择的扫掠扩展；不能与内置兼容参数同时提供。
        /// </summary>
        public readonly AreaSweepDefinition? SweepExtension;

        /// <summary>
        /// 创建区域生成参数，约束内半径、启用延迟和跟随标识；其余取值由区域世界在生成时处理。
        /// </summary>
        public AreaSpawnParams(
            int ownerId,
            in Vec3 center,
            float radius,
            int lifetimeFrames,
            int collisionLayerMask,
            int stayIntervalFrames,
            OverlapShapeKind shapeKind = OverlapShapeKind.Circle,
            Vec3 forward = default,
            float halfAngleDeg = 0f,
            float width = 0f,
            float length = 0f,
            bool anchorAtOrigin = true,
            float radiusGrowthPerFrame = 0f,
            float initialRadius = 0f,
            int armDelayFrames = 0,
            bool consumeOnFirstEnter = false,
            bool followOwner = false,
            int followActorId = 0,
            long rootContextId = 0,
            int groupKey = 0,
            bool claimTargetsWithinGroup = false,
            float innerRadius = 0f,
            bool boundarySweep = false,
            AreaRectangleGrowth rectangleGrowth = default,
            AreaRotationSweep rotationSweep = default,
            AreaSweepDefinition? sweepExtension = null)
        {
            OwnerId = ownerId;
            Center = center;
            Radius = radius;
            InnerRadius = Math.Max(0f, Math.Min(innerRadius, radius));
            LifetimeFrames = lifetimeFrames;
            CollisionLayerMask = collisionLayerMask;
            StayIntervalFrames = stayIntervalFrames;
            ShapeKind = shapeKind;
            Forward = forward;
            HalfAngleDeg = halfAngleDeg;
            Width = width;
            Length = length;
            AnchorAtOrigin = anchorAtOrigin;
            RadiusGrowthPerFrame = radiusGrowthPerFrame;
            InitialRadius = initialRadius;
            ArmDelayFrames = armDelayFrames > 0 ? armDelayFrames : 0;
            ConsumeOnFirstEnter = consumeOnFirstEnter;
            FollowOwner = followOwner;
            FollowActorId = followActorId > 0 ? followActorId : ownerId;
            RootContextId = rootContextId;
            GroupKey = groupKey;
            ClaimTargetsWithinGroup = claimTargetsWithinGroup;
            BoundarySweep = boundarySweep;
            RectangleGrowth = rectangleGrowth;
            RotationSweep = rotationSweep;
            SweepExtension = sweepExtension;
        }

        /// <summary>
        /// 使用新位置重新构造参数，保留其他配置并沿用公开构造的取值规则。
        /// </summary>
        public AreaSpawnParams WithCenter(in Vec3 center)
        {
            return new AreaSpawnParams(OwnerId, center, Radius, LifetimeFrames, CollisionLayerMask, StayIntervalFrames,
                ShapeKind, Forward, HalfAngleDeg, Width, Length, AnchorAtOrigin, RadiusGrowthPerFrame, InitialRadius, ArmDelayFrames, ConsumeOnFirstEnter, FollowOwner, FollowActorId,
                RootContextId, GroupKey, ClaimTargetsWithinGroup, InnerRadius, BoundarySweep, RectangleGrowth, RotationSweep, SweepExtension);
        }
    }
}

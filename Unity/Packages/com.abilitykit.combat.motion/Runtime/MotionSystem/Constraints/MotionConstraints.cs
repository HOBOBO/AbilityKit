using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Constraints
{
    /// <summary>
    /// 定义运动末端发生重叠时由碰撞求解器采取的处理方式。
    /// </summary>
    public enum MotionEndOverlapPolicy
    {
        /// <summary>
        /// 拒绝落入重叠区域的位移，返回零位移。
        /// </summary>
        Reject = 0,
        /// <summary>
        /// 保留碰撞前阶段已求得的候选位移，不为重叠末端另作投影。
        /// </summary>
        ClampToLastValid = 1,
        /// <summary>
        /// 尝试将末端投影到邻近可用位置；投影失败时拒绝位移。
        /// </summary>
        ProjectToNearestFree = 2,
        /// <summary>
        /// 允许候选末端保留在障碍物内，不执行重叠修正。
        /// </summary>
        AllowInside = 3,
        /// <summary>
        /// 沿原运动方向搜索可用落点；方向投影失败时拒绝位移。
        /// </summary>
        ProjectAlongDirection = 4,
    }

    /// <summary>
    /// 为运动求解器提供行进碰撞和末端重叠的值配置，不持有碰撞世界对象。
    /// </summary>
    public readonly struct MotionCollisionConstraints
    {
        /// <summary>
        /// 是否进行碰撞处理；关闭时求解器保留前置范围约束处理后的期望位移。
        /// </summary>
        public readonly bool Enable;
        /// <summary>
        /// 是否跳过沿途扫掠；开启后仍可按末端重叠策略处理落点。
        /// </summary>
        public readonly bool AllowPassThrough;
        /// <summary>
        /// 末端与障碍物重叠时采用的处理方式。
        /// </summary>
        public readonly MotionEndOverlapPolicy EndOverlapPolicy;

        /// <summary>
        /// 扫掠和末端重叠查询使用的碰撞半径，采用世界距离单位。
        /// </summary>
        public readonly float Radius;
        /// <summary>
        /// 碰撞后预留的接触边距，采用世界距离单位。
        /// </summary>
        public readonly float Skin;

        /// <summary>
        /// 传给碰撞查询的障碍层掩码；具体层定义由所用碰撞世界决定。
        /// </summary>
        public readonly int ObstacleMask;
        /// <summary>
        /// 传给碰撞查询的忽略层掩码。
        /// </summary>
        public readonly int IgnoreMask;

        /// <summary>
        /// 可选的碰撞选择键；零沿用当前碰撞世界，非零时要求碰撞世界支持对应选择。
        /// </summary>
        public readonly int SelectionKey;

        /// <summary>
        /// 命中后是否尝试沿墙切向继续移动；默认仅处理首次扫掠的结果。
        /// </summary>
        public readonly bool SlideAlongWalls;

        /// <summary>
        /// 沿墙滑动可执行的迭代上限；构造时至少设为 1。
        /// </summary>
        public readonly int MaxSlideIterations;

        /// <summary>
        /// 墙滑切向速度恢复率。0 保留投影后的切向速度，1 将未消耗的水平位移长度恢复到墙切线方向。
        /// </summary>
        public readonly float WallSlideSpeedRecovery;

        /// <summary>
        /// 创建碰撞配置；滑动迭代上限最少为 1，切向速度恢复率限制在 0 到 1。
        /// 半径和接触边距按传入值保存，不在这里判断几何是否合法。
        /// </summary>
        public MotionCollisionConstraints(
            bool enable,
            bool allowPassThrough,
            MotionEndOverlapPolicy endOverlapPolicy,
            float radius,
            float skin,
            int obstacleMask,
            int ignoreMask,
            bool slideAlongWalls = false,
            int maxSlideIterations = 2,
            float wallSlideSpeedRecovery = 0f,
            int selectionKey = 0)
        {
            Enable = enable;
            AllowPassThrough = allowPassThrough;
            EndOverlapPolicy = endOverlapPolicy;
            Radius = radius;
            Skin = skin;
            ObstacleMask = obstacleMask;
            IgnoreMask = ignoreMask;
            SelectionKey = selectionKey;
            SlideAlongWalls = slideAlongWalls;
            MaxSlideIterations = maxSlideIterations < 1 ? 1 : maxSlideIterations;
            WallSlideSpeedRecovery = wallSlideSpeedRecovery < 0f
                ? 0f
                : wallSlideSpeedRecovery > 1f
                    ? 1f
                    : wallSlideSpeedRecovery;
        }

        /// <summary>
        /// 返回关闭碰撞、允许穿过障碍且允许末端在障碍内的配置。
        /// </summary>
        public static MotionCollisionConstraints Disabled => new MotionCollisionConstraints(
            enable: false,
            allowPassThrough: true,
            endOverlapPolicy: MotionEndOverlapPolicy.AllowInside,
            radius: 0f,
            skin: 0f,
            obstacleMask: 0,
            ignoreMask: 0);
    }

    /// <summary>
    /// 指定期望末端越过水平活动范围时的处理方式。
    /// </summary>
    public enum MotionLeashPolicy
    {
        /// <summary>
        /// 拒绝越界移动，返回零位移。
        /// </summary>
        Reject = 0,
        /// <summary>
        /// 把越界末端投影回水平半径边界，保留原竖直位移。
        /// </summary>
        ClampToRadius = 1,
    }

    /// <summary>
    /// 配置以给定点为圆心的水平活动范围，供碰撞解算前限制期望位移。
    /// </summary>
    public readonly struct MotionLeashConstraints
    {
        /// <summary>
        /// 是否请求应用活动范围约束；内置求解器还要求半径为正。
        /// </summary>
        public readonly bool Enable;
        /// <summary>
        /// 活动范围中心；内置求解器仅使用其 X 和 Z 分量。
        /// </summary>
        public readonly Vec3 Center;
        /// <summary>
        /// 水平活动范围的半径，采用世界距离单位；非正半径时内置求解器跳过限制。
        /// </summary>
        public readonly float Radius;
        /// <summary>
        /// 期望落点超出半径时使用的处理方式。
        /// </summary>
        public readonly MotionLeashPolicy Policy;

        /// <summary>
        /// 保存活动范围开关、中心、半径与处理方式，不在构造时钳制半径。
        /// </summary>
        public MotionLeashConstraints(bool enable, in Vec3 center, float radius, MotionLeashPolicy policy)
        {
            Enable = enable;
            Center = center;
            Radius = radius;
            Policy = policy;
        }

        /// <summary>
        /// 返回关闭活动范围限制的配置。
        /// </summary>
        public static MotionLeashConstraints Disabled => new MotionLeashConstraints(
            enable: false,
            center: Vec3.Zero,
            radius: 0f,
            policy: MotionLeashPolicy.ClampToRadius);
    }

    /// <summary>
    /// 合并碰撞和水平活动范围配置；两部分可以独立替换或关闭。
    /// </summary>
    public readonly struct MotionConstraints
    {
        /// <summary>
        /// 控制扫掠、末端重叠和墙面滑动的碰撞约束。
        /// </summary>
        public readonly MotionCollisionConstraints Collision;
        /// <summary>
        /// 在碰撞处理前限制水平活动范围的约束。
        /// </summary>
        public readonly MotionLeashConstraints Leash;

        /// <summary>
        /// 按值保存碰撞和活动范围配置，不执行求解。
        /// </summary>
        public MotionConstraints(in MotionCollisionConstraints collision, in MotionLeashConstraints leash)
        {
            Collision = collision;
            Leash = leash;
        }

        /// <summary>
        /// 返回同时关闭碰撞和活动范围限制的组合配置。
        /// </summary>
        public static MotionConstraints Disabled => new MotionConstraints(MotionCollisionConstraints.Disabled, MotionLeashConstraints.Disabled);

        /// <summary>
        /// 返回使用新碰撞约束的副本，保留活动范围约束。
        /// </summary>
        public MotionConstraints WithCollision(in MotionCollisionConstraints collision)
        {
            return new MotionConstraints(in collision, in Leash);
        }

        /// <summary>
        /// 返回使用新活动范围约束的副本，保留碰撞约束。
        /// </summary>
        public MotionConstraints WithLeash(in MotionLeashConstraints leash)
        {
            return new MotionConstraints(in Collision, in leash);
        }

        /// <summary>
        /// 不读取配置字段，仅将三维期望位移按长度限制到给定最大距离。
        /// 非正距离上限、零向量或需要缩放却无法稳定求方向时返回零位移。
        /// </summary>
        public Vec3 ClampDelta(in Vec3 desiredDelta, float maxDistance)
        {
            if (maxDistance <= 0f) return Vec3.Zero;
            var d2 = desiredDelta.SqrMagnitude;
            if (d2 <= 0f) return Vec3.Zero;
            if (d2 <= maxDistance * maxDistance) return desiredDelta;
            var len = DeterministicMathBridge.Magnitude(in desiredDelta);
            if (len <= 1e-6f) return Vec3.Zero;
            var s = maxDistance / len;
            return new Vec3(desiredDelta.X * s, desiredDelta.Y * s, desiredDelta.Z * s);
        }
    }
}

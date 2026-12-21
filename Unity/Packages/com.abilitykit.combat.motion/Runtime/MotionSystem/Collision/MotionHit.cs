using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Collision
{
    /// <summary>
    /// 运动扫掠的一次阻挡命中；沿墙多次扫掠时，内置求解器保留最后一次阻挡。
    /// </summary>
    public readonly struct MotionHit
    {
        /// <summary>
        /// 指示是否发生阻挡；为假时不应使用其余字段。
        /// </summary>
        public readonly bool Hit;
        /// <summary>
        /// 后端返回的被命中目标标识；具体身份由碰撞世界定义。
        /// </summary>
        public readonly int TargetId;
        /// <summary>
        /// 世界空间的接触法线；滑动求解使用其水平分量。
        /// </summary>
        public readonly Vec3 Normal;
        /// <summary>
        /// 命中所在扫掠段的归一化进度；不表示整帧滑动轨迹的进度。
        /// </summary>
        public readonly float Time01;

        /// <summary>
        /// 按原值记录一次命中，调用方负责提供有效目标、法线和归一化进度。
        /// </summary>
        public MotionHit(bool hit, int targetId, in Vec3 normal, float time01)
        {
            Hit = hit;
            TargetId = targetId;
            Normal = normal;
            Time01 = time01;
        }

        /// <summary>
        /// 无阻挡命中的结果，目标、法线和进度均为零。
        /// </summary>
        public static MotionHit None => new MotionHit(false, 0, Vec3.Zero, 0f);
    }
}

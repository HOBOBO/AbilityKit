using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Collision
{
    /// <summary>
    /// 一次运动求解后的实际位移与可选碰撞命中。
    /// </summary>
    public readonly struct MotionSolveResult
    {
        /// <summary>
        /// 调用方应叠加到求解起点的世界空间位移，已包含求解器采用的约束修正。
        /// </summary>
        public readonly Vec3 AppliedDelta;
        /// <summary>
        /// 求解器保留的阻挡命中；无命中时不代表位移未经约束修正。
        /// </summary>
        public readonly MotionHit Hit;

        /// <summary>
        /// 将求解得到的位移与命中组合成返回值，不提交运动状态。
        /// </summary>
        public MotionSolveResult(in Vec3 appliedDelta, in MotionHit hit)
        {
            AppliedDelta = appliedDelta;
            Hit = hit;
        }

        /// <summary>
        /// 创建没有阻挡命中的结果，按原值保留给定的实际位移。
        /// </summary>
        public static MotionSolveResult NoHit(in Vec3 appliedDelta) => new MotionSolveResult(appliedDelta, MotionHit.None);
    }
}

using AbilityKit.Combat.MotionSystem.Constraints;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 单次推进的位移、速度与碰撞策略输出，可由调用方复用。
    /// </summary>
    public struct MotionOutput
    {
        /// <summary>
        /// 求解前由来源贡献累计得到的期望位移。
        /// </summary>
        public Vec3 DesiredDelta;
        /// <summary>
        /// 本次求解器返回并写入位置的实际位移。
        /// </summary>
        public Vec3 AppliedDelta;
        /// <summary>
        /// 实际位移除以正步长得到的速度；非正步长时管线输出零。
        /// </summary>
        public Vec3 NewVelocity;
        /// <summary>
        /// 本步来源推进后的朝向，管线直接从运动状态读取。
        /// </summary>
        public Vec3 NewForward;

        /// <summary>
        /// 主导来源提供的碰撞约束；仅在覆盖标记为真时读取。
        /// </summary>
        public MotionCollisionConstraints DominantCollisionPolicy;

        /// <summary>
        /// 表示本步是否选到了来源提供的碰撞覆盖策略。
        /// </summary>
        public bool HasDominantCollisionPolicy;

        /// <summary>
        /// 为本次碰撞求解提供覆盖策略的来源引用；未选中时为空。
        /// </summary>
        public IMotionSource CollisionSource;

        /// <summary>
        /// 清零运动向量并清除碰撞覆盖标记及来源引用；不重写失效的碰撞策略值。
        /// </summary>
        public void Clear()
        {
            DesiredDelta = Vec3.Zero;
            AppliedDelta = Vec3.Zero;
            NewVelocity = Vec3.Zero;
            NewForward = Vec3.Zero;
            HasDominantCollisionPolicy = false;
            CollisionSource = null;
        }
    }
}

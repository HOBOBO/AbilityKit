using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 由宿主提供并由管线逐步更新的实体运动状态。
    /// </summary>
    public struct MotionState
    {
        /// <summary>
        /// 实体当前世界位置，求解成功返回的实际位移会累加到此处。
        /// </summary>
        public Vec3 Position;
        /// <summary>
        /// 上次管线推进的速度，单位为位移单位每秒。
        /// </summary>
        public Vec3 Velocity;
        /// <summary>
        /// 实体当前朝向，可由运动来源更新；基础移动可据此解释本地输入。
        /// </summary>
        public Vec3 Forward;
        /// <summary>
        /// 推进时累加的公共时间，单位为秒；不是各来源独立的计时状态。
        /// </summary>
        public float Time;

        /// <summary>
        /// 从给定位置初始化，速度与时间为零，朝向为世界正 Z 方向。
        /// </summary>
        public MotionState(in Vec3 position)
        {
            Position = position;
            Velocity = Vec3.Zero;
            Forward = new Vec3(0f, 0f, 1f);
            Time = 0f;
        }
    }
}

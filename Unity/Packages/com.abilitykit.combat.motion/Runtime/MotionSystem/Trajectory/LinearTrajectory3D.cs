using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Trajectory
{
    /// <summary>
    /// 在固定时长内从起点匀速插值到终点的直线轨迹。
    /// </summary>
    public sealed class LinearTrajectory3D : ITrajectory3D
    {
        private readonly Vec3 _start;
        private readonly Vec3 _end;
        private readonly float _duration;
        private readonly Vec3 _dir;

        /// <summary>
        /// 按起点、终点和时长创建直线轨迹，并预计算运动朝向。
        /// </summary>
        /// <param name="start">时间为零时的位置。</param>
        /// <param name="end">到达总时长时的位置。</param>
        /// <param name="duration">时长（秒）；非正值回退为 0.0001 秒。</param>
        public LinearTrajectory3D(in Vec3 start, in Vec3 end, float duration)
        {
            _start = start;
            _end = end;
            _duration = duration <= 0f ? 0.0001f : duration;

            var d = end - start;
            var mag = DeterministicMathBridge.Magnitude(in d);
            _dir = mag > 0.00001f ? d / mag : new Vec3(0f, 0f, 1f);
        }

        /// <summary>
        /// 返回应用了最小时长回退后的轨迹时长，单位为秒。
        /// </summary>
        public float Duration => _duration;

        /// <summary>
        /// 在起点与终点之间线性插值；起点以前和终点以后分别返回对应端点。
        /// </summary>
        public Vec3 SamplePosition(float time)
        {
            var t = time / _duration;
            if (t <= 0f) return _start;
            if (t >= 1f) return _end;
            return _start + (_end - _start) * t;
        }

        /// <summary>
        /// 返回固定朝向，不使用采样时间；起终点过近时使用正 Z 轴。
        /// </summary>
        public bool TrySampleForward(float time, out Vec3 forward)
        {
            forward = _dir;
            return true;
        }
    }
}

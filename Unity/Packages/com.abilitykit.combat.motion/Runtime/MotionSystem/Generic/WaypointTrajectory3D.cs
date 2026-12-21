using System;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.MotionSystem.Trajectory;

namespace AbilityKit.Combat.MotionSystem.Generic
{
    /// <summary>
    /// 按路点顺序以固定速率推进的折线路径；以各段累计长度确定采样位置。
    /// </summary>
    public sealed class WaypointTrajectory3D : ITrajectory3D
    {
        private readonly Vec3[] _points;
        private readonly float[] _cumulative;
        private readonly float _speed;
        private readonly float _duration;

        /// <summary>
        /// 复制路点并预计算各段累计长度，外部修改原数组不影响轨迹。
        /// </summary>
        /// <param name="points">按行进顺序排列的路点；空引用按无路点处理。</param>
        /// <param name="speed">每秒行进距离；非正值回退为 0.0001。</param>
        public WaypointTrajectory3D(Vec3[] points, float speed)
        {
            _points = CopyPoints(points);
            _speed = speed <= 0f ? 0.0001f : speed;

            if (_points.Length < 2)
            {
                _cumulative = Array.Empty<float>();
                _duration = 0f;
                return;
            }

            _cumulative = new float[_points.Length];
            _cumulative[0] = 0f;

            var total = 0f;
            for (int i = 1; i < _points.Length; i++)
            {
                var segVec = _points[i] - _points[i - 1];
                var seg = DeterministicMathBridge.Magnitude(in segVec);
                total += seg;
                _cumulative[i] = total;
            }

            _duration = total / _speed;
        }

        /// <summary>
        /// 返回采样采用的速率，单位为距离每秒。
        /// </summary>
        public float Speed => _speed;

        /// <summary>
        /// 返回折线总长度除以速率得到的时长；不足两个路点时为零。
        /// </summary>
        public float Duration => _duration;

        /// <summary>
        /// 按累计路程在线段内插值；越界时间取端点，无路点时返回零向量。
        /// </summary>
        /// <remarks>单点路径返回该点；多点路径的总时长不为正时返回末点。</remarks>
        public Vec3 SamplePosition(float time)
        {
            if (_points.Length == 0) return Vec3.Zero;
            if (_points.Length == 1) return _points[0];
            if (_duration <= 0f) return _points[_points.Length - 1];

            if (time <= 0f) return _points[0];
            if (time >= _duration) return _points[_points.Length - 1];

            var dist = time * _speed;

            var idx = FindSegmentIndex(dist);
            if (idx <= 0) return _points[0];

            var prevDist = _cumulative[idx - 1];
            var segDist = _cumulative[idx] - prevDist;
            if (segDist <= 0.00001f) return _points[idx];

            var u = (dist - prevDist) / segDist;
            return _points[idx - 1] + (_points[idx] - _points[idx - 1]) * u;
        }

        /// <summary>
        /// 返回采样所在段的方向；不足两个路点时返回假。
        /// </summary>
        /// <remarks>越界时间钳制到轨迹范围；零时长的多点路径使用首尾差向量归一化。</remarks>
        public bool TrySampleForward(float time, out Vec3 forward)
        {
            forward = new Vec3(0f, 0f, 1f);
            if (_points.Length < 2) return false;

            if (_duration <= 0f)
            {
                var overall = _points[_points.Length - 1] - _points[0];
                forward = DeterministicMathBridge.Normalize(in overall);
                return true;
            }

            var t = time;
            if (t < 0f) t = 0f;
            if (t > _duration) t = _duration;

            var dist = t * _speed;
            var idx = FindSegmentIndex(dist);
            if (idx <= 0) idx = 1;
            if (idx >= _points.Length) idx = _points.Length - 1;

            var d = _points[idx] - _points[idx - 1];
            var mag = DeterministicMathBridge.Magnitude(in d);
            forward = mag > 0.00001f ? d / mag : new Vec3(0f, 0f, 1f);
            return true;
        }

        private int FindSegmentIndex(float dist)
        {
            int lo = 1;
            int hi = _cumulative.Length - 1;

            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                var v = _cumulative[mid];
                if (v < dist)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (lo < 1) return 1;
            if (lo >= _cumulative.Length) return _cumulative.Length - 1;
            return lo;
        }

        private static Vec3[] CopyPoints(Vec3[] points)
        {
            if (points == null || points.Length == 0) return Array.Empty<Vec3>();
            var copy = new Vec3[points.Length];
            Array.Copy(points, copy, points.Length);
            return copy;
        }
    }
}

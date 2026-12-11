using System;
using System.Threading;

namespace AbilityKit.Triggering.Runtime.Time
{
    /// <summary>
    /// 将宿主显式提供的毫秒增量换算成固定步长帧；不读取 Unity 时钟。
    /// 未达到完整帧的时间保留到下次推进。
    /// </summary>
    public sealed class UnityFrameClock : IFrameClock
    {
        private float _accumulatedTime;
        private long _currentFrame;
        private readonly float _fixedFrameDurationMs;

        /// <summary>
        /// 从零帧开始计时。调用方须提供有限的正数作为每帧毫秒数，构造时不校验。
        /// </summary>
        public UnityFrameClock(float fixedFrameDurationMs = 16.667f)
        {
            _fixedFrameDurationMs = fixedFrameDurationMs;
            _currentFrame = 0;
            _accumulatedTime = 0f;
        }

        /// <summary>
        /// 当前帧号
        /// </summary>
        public long CurrentFrame => _currentFrame;

        /// <summary>
        /// 每帧的毫秒数（固定值）
        /// </summary>
        public float FrameDurationMs => _fixedFrameDurationMs;

        /// <summary>
        /// 累加宿主给定的毫秒增量；每达到一个固定步长推进一帧，一次可推进零帧或多帧。
        /// </summary>
        public void AdvanceFrame(float deltaTimeMs)
        {
            _accumulatedTime += deltaTimeMs;
            while (_accumulatedTime >= _fixedFrameDurationMs)
            {
                _accumulatedTime -= _fixedFrameDurationMs;
                _currentFrame++;
            }
        }

        /// <summary>
        /// 强制设置帧号（用于回滚/同步）
        /// </summary>
        public void SetFrame(long frame)
        {
            _currentFrame = frame;
            _accumulatedTime = 0f;
        }

        /// <summary>
        /// 重置时钟
        /// </summary>
        public void Reset()
        {
            _currentFrame = 0;
            _accumulatedTime = 0f;
        }

        /// <summary>
        /// 以毫秒数除以每帧时长并四舍六入、平局取偶；将负帧数截为零。
        /// </summary>
        public long MsToFrame(float ms)
        {
            var frames = (long)Math.Round(ms / _fixedFrameDurationMs);
            return frames < 0 ? 0 : frames;
        }

        /// <summary>
        /// 以帧数乘以固定帧时长，返回毫秒数；不读取累计余量。
        /// </summary>
        public float FrameToMs(long frame)
        {
            return frame * _fixedFrameDurationMs;
        }
    }
}

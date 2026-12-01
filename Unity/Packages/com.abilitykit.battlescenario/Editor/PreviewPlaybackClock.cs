using System;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 将编辑器时间换算成固定速率的预览帧，不控制模拟或同步时钟。
    /// </summary>
    public sealed class PreviewPlaybackClock
    {
        private const double MaxElapsedPerUpdate = 0.12d;
        private double _lastTime;
        private double _fraction;

        /// <summary>
        /// 当前帧与下一帧之间的插值进度。
        /// </summary>
        public float FrameFraction => (float)_fraction;

        /// <summary>
        /// 以调用方提供的当前秒数重新计时，不保留之前的插值进度。
        /// </summary>
        public void Reset(double now)
        {
            _lastTime = now;
            _fraction = 0d;
        }

        /// <summary>
        /// 返回本次应顺序播放的整帧数，保留小数帧；编辑器卡顿后不追赶全部积压时间。
        /// </summary>
        public int Advance(double now, int tickRate)
        {
            _fraction += Math.Max(0d, Math.Min(now - _lastTime, MaxElapsedPerUpdate)) * tickRate;
            _lastTime = now;
            var frames = (int)_fraction;
            _fraction -= frames;
            return frames;
        }
    }
}

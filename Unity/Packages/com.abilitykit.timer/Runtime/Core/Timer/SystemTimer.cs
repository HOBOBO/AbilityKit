using System.Runtime.CompilerServices;

namespace AbilityKit.Timer
{
    /// <summary>
    /// 使用系统秒表测量真实经过时间；已启动的结构体副本共享底层秒表。
    /// </summary>
    public struct SystemTimer : ITimer
    {
        private System.Diagnostics.Stopwatch _sw;

        /// <summary>
        /// 获取真实经过的秒数；未启动时返回零。
        /// </summary>
        public float Elapsed => _sw == null ? 0f : (float)_sw.Elapsed.TotalSeconds;

        /// <summary>
        /// 从零开始计时；首次调用创建秒表，后续调用重启已有秒表。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Reset()
        {
            if (_sw == null)
                _sw = new System.Diagnostics.Stopwatch();
            _sw.Restart();
        }

        /// <summary>
        /// 判断已计秒数是否大于给定时长。
        /// </summary>
        public static bool operator >(SystemTimer timer, float duration) => timer.Elapsed > duration;

        /// <summary>
        /// 判断已计秒数是否小于给定时长。
        /// </summary>
        public static bool operator <(SystemTimer timer, float duration) => timer.Elapsed < duration;

        /// <summary>
        /// 判断已计秒数是否达到给定时长。
        /// </summary>
        public static bool operator >=(SystemTimer timer, float duration) => timer.Elapsed >= duration;

        /// <summary>
        /// 判断已计秒数是否不超过给定时长。
        /// </summary>
        public static bool operator <=(SystemTimer timer, float duration) => timer.Elapsed <= duration;

        /// <summary>
        /// 分别读取两个计时器，判断左侧已计秒数是否更大。
        /// </summary>
        public static bool operator >(SystemTimer a, SystemTimer b) => a.Elapsed > b.Elapsed;

        /// <summary>
        /// 分别读取两个计时器，判断左侧已计秒数是否更小。
        /// </summary>
        public static bool operator <(SystemTimer a, SystemTimer b) => a.Elapsed < b.Elapsed;
    }

    /// <summary>
    /// 计时器辅助方法
    /// </summary>
    public static class TimerUtility
    {
        /// <summary>
        /// 创建一个已开始的计时器
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SystemTimer CreateStarted()
        {
            var timer = new SystemTimer();
            timer.Reset();
            return timer;
        }
    }
}

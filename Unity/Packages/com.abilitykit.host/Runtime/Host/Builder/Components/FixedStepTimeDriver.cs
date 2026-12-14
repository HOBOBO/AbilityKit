using System;
using System.Threading;
using AbilityKit.Ability.Host.Framework;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 在线程池定时回调上以帧率的倒数秒推进宿主；有步进正在执行时跳过重叠回调，不追补丢失的调度。
    /// 宿主操作必须与该驱动串行协调；停止不会等待在途回调，不能仅凭停止标记开始销毁世界。
    /// </summary>
    public sealed class FixedStepTimeDriver : ITimeDriver
    {
        private readonly object _lifecycleSync = new object();
        private HostRuntime _runtime;
        private HostRuntimeOptions _options;
        private Timer _timer;
        private int _frameRate = 30;
        private int _isRunning;
        private int _isTicking;

        /// <summary>
        /// 定时推进是否标记为启用；为假不表示正在执行的步进已经结束。
        /// </summary>
        public bool IsRunning => Volatile.Read(ref _isRunning) != 0;

        /// <summary>
        /// 逻辑每秒步数，初始为三十，写入时至少为一。
        /// 运行中变更会影响后续传给世界的步长，不重新设置已启动定时器的调度周期。
        /// </summary>
        public int FrameRate
        {
            get => Volatile.Read(ref _frameRate);
            set => Volatile.Write(ref _frameRate, Math.Max(1, value));
        }

        /// <summary>
        /// 保存非空宿主与选项，不启动定时器；正在运行时拒绝绑定。
        /// </summary>
        public void Attach(HostRuntime runtime, HostRuntimeOptions options)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (options == null) throw new ArgumentNullException(nameof(options));

            lock (_lifecycleSync)
            {
                if (_isRunning != 0)
                    throw new InvalidOperationException("Cannot attach a time driver while it is running.");

                _runtime = runtime;
                _options = options;
            }
        }

        /// <summary>
        /// 停止定时器并解除宿主及选项引用，不等待已开始的步进，也不销毁宿主。
        /// </summary>
        public void Detach()
        {
            Stop();
            lock (_lifecycleSync)
            {
                _runtime = null;
                _options = null;
            }
        }

        /// <summary>
        /// 已绑定且未运行时启动线程池定时器；将帧率换算为按最近整数舍入、至少一毫秒的周期。
        /// 未绑定或已运行时不操作；启动失败时恢复停止标记、释放定时器并传播异常。
        /// </summary>
        public void Start()
        {
            lock (_lifecycleSync)
            {
                if (_isRunning != 0 || _runtime == null)
                    return;

                var intervalMs = Math.Max(1, (int)Math.Round(1000.0 / _frameRate));
                var timer = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);
                try
                {
                    Volatile.Write(ref _isRunning, 1);
                    timer.Change(intervalMs, intervalMs);
                    _timer = timer;
                }
                catch
                {
                    Volatile.Write(ref _isRunning, 0);
                    timer.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        /// 清除运行标记并释放当前定时器；可重复调用，但不等待已取得宿主引用的回调完成。
        /// </summary>
        public void Stop()
        {
            Timer timer;
            lock (_lifecycleSync)
            {
                Volatile.Write(ref _isRunning, 0);
                timer = _timer;
                _timer = null;
            }

            timer?.Dispose();
        }

        private void Tick(object state)
        {
            if (Volatile.Read(ref _isRunning) == 0 || Interlocked.CompareExchange(ref _isTicking, 1, 0) != 0)
                return;

            try
            {
                HostRuntime runtime;
                lock (_lifecycleSync)
                {
                    if (_isRunning == 0)
                        return;
                    runtime = _runtime;
                }

                /*
                 * 不在生命周期锁内执行宿主回调；退出锁后已经接受的步进可能晚于 Stop 完成。
                 */
                runtime?.Tick(1.0f / Volatile.Read(ref _frameRate));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FixedStepTimeDriver] Tick exception: {ex}");
            }
            finally
            {
                Volatile.Write(ref _isTicking, 0);
            }
        }
    }
}

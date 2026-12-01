using System;

namespace AbilityKit.Timer
{
    /// <summary>
    /// 管理一组由宿主提供步长的调度任务，不自行读取逻辑时间。
    /// </summary>
    public interface IScheduler
    {
        /// <summary>
        /// 获取或设置标识调度器的名称。
        /// </summary>
        string Name { get; set; }

        /// <summary>
        /// 获取队列中的任务数量，可能包含尚未移除的终态任务。
        /// </summary>
        int Count { get; }

        /// <summary>
        /// 注册一个按秒计时、到期最多触发一次的任务。
        /// </summary>
        IScheduledTask ScheduleDelay(Action callback, float delaySeconds);

        /// <summary>
        /// 注册一个按秒间隔触发的任务，可设置时长和次数上限。
        /// </summary>
        IScheduledTask SchedulePeriodic(Action callback, float periodSeconds, float durationSeconds = -1, int maxExecutions = -1);

        /// <summary>
        /// 注册一个随调度推进的任务，可设置自然到期时调用的回调。
        /// </summary>
        IScheduledTask ScheduleContinuous(Action<float> onTick, Action onComplete = null, float durationSeconds = -1);

        /// <summary>
        /// 请求取消当前队列中的全部任务。
        /// </summary>
        void CancelAll();

        /// <summary>
        /// 请求取消名称完全匹配的所有任务。
        /// </summary>
        void CancelByName(string name);

        /// <summary>
        /// 使用有限、非负的秒增量推进任务；允许传入零。具体实现可限制其计时格式所能表示的步长。
        /// </summary>
        void Tick(float deltaTime);
    }
}

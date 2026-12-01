using System;

namespace AbilityKit.Continuous
{
    /// <summary>
    /// 定义持续对象的生命周期入口；计时、状态转换和业务资源由实现管理。
    /// </summary>
    /// <remarks>
    /// 默认管理器不推进实例时间。实现进入终态后应发送结束事件，以便管理器解除登记。
    /// </remarks>
    public interface IContinuous
    {
        /// <summary>
        /// 配置
        /// </summary>
        IContinuousConfig Config { get; }

        /// <summary>
        /// 当前状态
        /// </summary>
        ContinuousState State { get; }

        /// <summary>
        /// 已激活
        /// </summary>
        bool IsActive { get; }

        /// <summary>
        /// 已终止（Expired 或 Aborted）
        /// </summary>
        bool IsTerminated { get; }

        /// <summary>
        /// 已暂停
        /// </summary>
        bool IsPaused { get; }

        /// <summary>
        /// 已消耗的时间（秒）
        /// </summary>
        float ElapsedSeconds { get; }

        /// <summary>
        /// 激活持续体
        /// </summary>
        void Activate();

        /// <summary>
        /// 暂停持续体
        /// </summary>
        void Pause();

        /// <summary>
        /// 恢复持续体
        /// </summary>
        void Resume();

        /// <summary>
        /// 结束持续体。
        /// </summary>
        void End(ContinuousEndReason reason);

        /// <summary>
        /// 中止持续体
        /// </summary>
        /// <param name="reason">中止原因</param>
        void Abort(string reason);

        /// <summary>
        /// 实例进入终态后发出的通知；默认管理器订阅它以清理注册与活动索引。
        /// </summary>
        event Action<IContinuous, ContinuousEndReason> OnEnded;
    }
}

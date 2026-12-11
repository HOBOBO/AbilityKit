using System;
using AbilityKit.Continuous;

namespace AbilityKit.Triggering.Runtime.Continuous
{
    /// <summary>
    /// 过程单元 (ProcessUnit)
    /// 
    /// 主动执行的持续体，继承 IContinuous 并附加主动执行能力。
    /// 管线 Tick 它，它有内部时钟和逐帧逻辑。
    /// 它响应 Pause/Resume/Abort 时，会把这些调用传递给内部的 Executor。
    /// </summary>
    public abstract class ProcessUnit : IContinuous
    {
        #region IContinuous Members

        /// <summary>
        /// 当前持续执行实例采用的配置，不包含可变执行进度。
        /// </summary>
        /// <inheritdoc />
        public IContinuousConfig Config { get; protected set; }

        /// <summary>
        /// 当前生命周期状态，由激活、暂停及终止等路径更新。
        /// </summary>
        /// <inheritdoc />
        public ContinuousState State { get; protected set; } = ContinuousState.Inactive;

        /// <summary>
        /// 仅在活动状态下为真，不把暂停视为活动。
        /// </summary>
        /// <inheritdoc />
        public bool IsActive => State == ContinuousState.Active;

        /// <summary>
        /// 仅在自然到期或已中止的终态为真。
        /// </summary>
        /// <inheritdoc />
        public bool IsTerminated => State == ContinuousState.Expired || State == ContinuousState.Aborted;

        /// <summary>
        /// 表示已暂停，等待宿主显式恢复。
        /// </summary>
        /// <inheritdoc />
        public bool IsPaused => State == ContinuousState.Paused;

        /// <summary>
        /// 已累计的推进时间，以秒为单位，不读取系统时钟。
        /// </summary>
        /// <inheritdoc />
        public float ElapsedSeconds { get; protected set; }

        /// <summary>
        /// 实例进入终态时带原因通知订阅者；不会因多次终止请求重复通知。
        /// </summary>
        /// <inheritdoc />
        public event Action<IContinuous, ContinuousEndReason> OnEnded;

        /// <summary>
        /// 只从未激活状态进入运行状态，其余状态保持不变。
        /// </summary>
        /// <inheritdoc />
        public virtual void Activate()
        {
            if (State != ContinuousState.Inactive)
                return;

            State = ContinuousState.Activating;
            OnActivated();
            State = ContinuousState.Active;
        }

        /// <summary>
        /// 只将活动实例切换为暂停状态，不结束实例。
        /// </summary>
        /// <inheritdoc />
        public virtual void Pause()
        {
            if (State != ContinuousState.Active)
                return;

            State = ContinuousState.Paused;
            OnPaused();
        }

        /// <summary>
        /// 只从暂停状态回到活动状态，不补跑暂停期间的时间。
        /// </summary>
        /// <inheritdoc />
        public virtual void Resume()
        {
            if (State != ContinuousState.Paused)
                return;

            State = ContinuousState.Active;
            OnResumed();
        }

        /// <summary>
        /// 按给定原因结束实例；已处于终态时不再触发结束流程。
        /// </summary>
        /// <inheritdoc />
        public virtual void End(ContinuousEndReason reason)
        {
            if (IsTerminated)
                return;

            if (reason == ContinuousEndReason.Completed)
            {
                State = ContinuousState.Expired;
                OnExpired();
                RaiseEnded(ContinuousEndReason.Completed);
                return;
            }

            State = ContinuousState.Aborted;
            OnAborted(reason.ToString());
            RaiseEnded(reason);
        }

        /// <summary>
        /// 以中止结束实例并报告诊断原因；终态实例不重复处理。
        /// </summary>
        /// <inheritdoc />
        public virtual void Abort(string reason)
        {
            if (IsTerminated)
                return;

            State = ContinuousState.Aborted;
            OnAborted(reason);
            RaiseEnded(ContinuousEndReason.Interrupted);
        }

        #endregion

        #region Protected Virtual Methods (Override Points)

        /// <summary>
        /// 激活时被调用
        /// </summary>
        protected virtual void OnActivated() { }

        /// <summary>
        /// 暂停时被调用
        /// </summary>
        protected virtual void OnPaused() { }

        /// <summary>
        /// 恢复时被调用
        /// </summary>
        protected virtual void OnResumed() { }

        /// <summary>
        /// 中止时被调用
        /// </summary>
        protected virtual void OnAborted(string reason) { }

        /// <summary>
        /// 正常过期时被调用
        /// </summary>
        protected virtual void OnExpired() { }

        /// <summary>
        /// Tick 时被调用（仅在 Active 状态下）
        /// </summary>
        protected virtual void OnTick(float deltaTimeSeconds) { }

        #endregion

        #region Internal Update (Called by manager)

        /// <summary>
        /// 内部更新方法，由 ContinuousManager 或外部系统调用
        /// </summary>
        internal void InternalTick(float deltaTimeSeconds)
        {
            if (State != ContinuousState.Active)
                return;

            ElapsedSeconds += deltaTimeSeconds;
            OnTick(deltaTimeSeconds);

            /*
             * 检查时长（如果实现了 IDurationConfig）
             */
            var durationConfig = Config as IDurationConfig;
            if (durationConfig?.DurationSeconds != null && ElapsedSeconds >= durationConfig.DurationSeconds.Value)
            {
                Expire();
            }
        }

        #endregion

        #region Protected Methods

        /// <summary>
        /// 触发正常结束
        /// </summary>
        protected void Expire()
        {
            End(ContinuousEndReason.Completed);
        }

        /// <summary>
        /// 触发结束事件
        /// </summary>
        protected void RaiseEnded(ContinuousEndReason reason)
        {
            OnEnded?.Invoke(this, reason);
        }

        #endregion

        #region Constructor

        /// <summary>
        /// 创建过程单元
        /// </summary>
        protected ProcessUnit(IContinuousConfig config)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
        }

        #endregion
    }
}

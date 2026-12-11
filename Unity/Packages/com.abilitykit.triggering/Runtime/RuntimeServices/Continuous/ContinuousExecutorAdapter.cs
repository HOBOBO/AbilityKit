using System;
using AbilityKit.Continuous;

namespace AbilityKit.Triggering.Runtime.Continuous
{
    /// <summary>
    /// 持续执行器适配器
    /// 
    /// 将现有的 ContinuousExecutorBase 与新的 IContinuous 接口桥接。
    /// 使用此适配器可以让已有的 ContinuousExecutorBase 实现被 ContinuousManager 管理。
    /// 
    /// 使用方式：
    /// 1. 继承 ContinuousExecutorAdapter 而不是直接继承 ContinuousExecutorBase
    /// 2. 实现 CreateContext 方法
    /// 3. 在业务层通过 ContinuousManager 管理生命周期
    /// </summary>
    /// <typeparam name="TCtx">上下文类型</typeparam>
    public abstract class ContinuousExecutorAdapter<TCtx> : ContinuousExecutorBase<TCtx>, IContinuous
        where TCtx : class
    {
        #region IContinuous Members

        /// <summary>
        /// 当前持续执行实例采用的配置，不包含可变执行进度。
        /// </summary>
        /// <inheritdoc />
        public IContinuousConfig Config { get; }

        /// <summary>
        /// 当前生命周期状态，由激活、暂停及终止等路径更新。
        /// </summary>
        /// <inheritdoc />
        public ContinuousState State { get; private set; } = ContinuousState.Inactive;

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
        /// 将底层累计推进的毫秒数转换为秒数。
        /// </summary>
        /// <inheritdoc />
        public float ElapsedSeconds => _elapsedMs / 1000f;

        /// <summary>
        /// 实例进入终态时带原因通知订阅者；不会因多次终止请求重复通知。
        /// </summary>
        /// <inheritdoc />
        public event Action<IContinuous, ContinuousEndReason> OnEnded;

        private float _elapsedMs;
        private bool _started;

        /// <summary>
        /// 首次激活时清空已过时间与启动标记；直到宿主推进前不运行子树。
        /// </summary>
        /// <inheritdoc />
        public void Activate()
        {
            if (State != ContinuousState.Inactive)
                return;

            State = ContinuousState.Activating;
            _elapsedMs = 0;
            _started = false;
            State = ContinuousState.Active;
        }

        /// <summary>
        /// 只将活动实例切换为暂停状态，不结束实例。
        /// </summary>
        /// <inheritdoc />
        public void Pause()
        {
            if (State != ContinuousState.Active)
                return;

            State = ContinuousState.Paused;
        }

        /// <summary>
        /// 只从暂停状态回到活动状态，不补跑暂停期间的时间。
        /// </summary>
        /// <inheritdoc />
        public void Resume()
        {
            if (State != ContinuousState.Paused)
                return;

            State = ContinuousState.Active;
        }

        /// <summary>
        /// 按结束原因通知兼容执行器正常完成或中断，然后派发结束事件。
        /// </summary>
        /// <inheritdoc />
        public void End(ContinuousEndReason reason)
        {
            if (IsTerminated)
                return;

            if (reason == ContinuousEndReason.Completed)
            {
                State = ContinuousState.Expired;
                var completedCtx = CreateContext();
                if (completedCtx != null)
                {
                    Terminate(EContinuousState.Completed, completedCtx);
                }

                OnExpiredCore();
                RaiseEnded(ContinuousEndReason.Completed);
                return;
            }

            State = ContinuousState.Aborted;
            var interruptedCtx = CreateContext();
            if (interruptedCtx != null)
            {
                Terminate(EContinuousState.Interrupted, interruptedCtx);
            }

            OnAbortedCore(reason.ToString());
            RaiseEnded(reason);
        }

        /// <summary>
        /// 以中止结束实例并报告诊断原因；终态实例不重复处理。
        /// </summary>
        /// <inheritdoc />
        public void Abort(string reason)
        {
            if (IsTerminated)
                return;

            State = ContinuousState.Aborted;

            var ctx = CreateContext();
            if (ctx != null)
            {
                Terminate(EContinuousState.Interrupted, ctx);
            }

            OnAbortedCore(reason);
            RaiseEnded(ContinuousEndReason.Interrupted);
        }

        #endregion

        #region Override Points (For Subclasses)

        /// <summary>
        /// 创建执行上下文
        /// </summary>
        protected abstract TCtx CreateContext();

        /// <summary>
        /// 激活时被调用（子类可override）
        /// </summary>
        protected virtual void OnActivatedCore() { }

        /// <summary>
        /// 暂停时被调用（子类可override）
        /// </summary>
        protected virtual void OnPausedCore() { }

        /// <summary>
        /// 恢复时被调用（子类可override）
        /// </summary>
        protected virtual void OnResumedCore() { }

        /// <summary>
        /// 中止时被调用（子类可override）
        /// </summary>
        protected virtual void OnAbortedCore(string reason) { }

        /// <summary>
        /// 正常过期时被调用（子类可override）
        /// </summary>
        protected virtual void OnExpiredCore() { }

        #endregion

        #region Internal Update

        /// <summary>
        /// 内部更新方法，由外部系统（如 ContinuousExecutorAdapterManager）调用
        /// </summary>
        internal void InternalTick(float deltaTimeMs)
        {
            if (State != ContinuousState.Active)
                return;

            _elapsedMs += deltaTimeMs;

            /*
             * 首次执行时调用 OnStart
             */
            if (!_started)
            {
                _started = true;
                var ctx = CreateContext();
                if (ctx != null)
                {
                    Start(ctx);
                    OnActivatedCore();
                }
            }

            var ctx2 = CreateContext();
            if (ctx2 != null)
            {
                Execute(deltaTimeMs, new ContinuousExecuteContextAdapter(_elapsedMs), ctx2);
            }

            /*
             * 检查时长（如果实现了 IDurationConfig）
             */
            var durationConfig = Config as IDurationConfig;
            if (durationConfig?.DurationSeconds != null && _elapsedMs >= durationConfig.DurationSeconds.Value * 1000f)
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
        /// 创建持续执行器适配器
        /// </summary>
        protected ContinuousExecutorAdapter(IContinuousConfig config)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
        }

        #endregion

        #region Private Helper

        /// <summary>
        /// 将外部持续执行的上下文参数适配为 Triggering 子树所需上下文。
        /// </summary>
        private class ContinuousExecuteContextAdapter : IContinuousTriggerInstance
        {
            public ContinuousExecuteContextAdapter(float elapsedMs)
            {
                ElapsedMs = elapsedMs;
            }

            public int InstanceId => 0;
            public int TriggerId => 0;
            public EContinuousState CurrentState => EContinuousState.Running;
            public int ExecutionCount => 0;
            public float ElapsedMs { get; }
            public float LastExecuteAtMs => ElapsedMs;
            public int MaxExecutions => -1;
            public bool CanBeInterrupted => true;
            public string InterruptReason => null;
            public bool IsCompleted => false;
            public bool IsTerminated => false;
        }

        #endregion
    }
}

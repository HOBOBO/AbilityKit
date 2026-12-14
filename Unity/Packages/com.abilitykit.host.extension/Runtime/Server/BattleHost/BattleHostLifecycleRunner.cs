using System;

namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 执行一个同步启动步骤；失败结果会中断后续步骤。
    /// </summary>
    public delegate BattleHostLifecycleResult BattleHostLifecycleStep(BattleHostStartContext context);

    /// <summary>
    /// 以指定间隔启动定时推进，由调用方负责实际定时器的创建与释放。
    /// </summary>
    public delegate BattleHostLifecycleResult BattleHostTimerStarter(BattleHostStartContext context, TimeSpan tickInterval);

    /// <summary>
    /// 清理宿主资源；启动失败时须允许只完成了一部分装配。
    /// </summary>
    public delegate void BattleHostLifecycleCleanup(BattleHostLifecycleErrorCode reason);

    /// <summary>
    /// 串行执行注入的启动、初始快照和定时步骤；资源创建与补偿由调用方提供的回调负责。
    /// </summary>
    public sealed class BattleHostLifecycleRunner
    {
        private readonly BattleHostState _state;
        private readonly BattleHostLifecycleStep _createHost;
        private readonly BattleHostLifecycleStep _resolveRuntime;
        private readonly BattleHostLifecycleStep _validateRuntimeStart;
        private readonly BattleHostLifecycleStep _startRuntime;
        private readonly BattleHostLifecycleStep _resolveSnapshotProvider;
        private readonly BattleHostLifecycleStep _publishInitialSnapshot;
        private readonly BattleHostTimerStarter _startTimer;
        private readonly BattleHostLifecycleCleanup _cleanup;

        /// <summary>
        /// 绑定同一个状态对象和全部非空回调；构造时不执行任何启动步骤。
        /// </summary>
        public BattleHostLifecycleRunner(
            BattleHostState state,
            BattleHostLifecycleStep createHost,
            BattleHostLifecycleStep resolveRuntime,
            BattleHostLifecycleStep validateRuntimeStart,
            BattleHostLifecycleStep startRuntime,
            BattleHostLifecycleStep resolveSnapshotProvider,
            BattleHostLifecycleStep publishInitialSnapshot,
            BattleHostTimerStarter startTimer,
            BattleHostLifecycleCleanup cleanup)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _createHost = createHost ?? throw new ArgumentNullException(nameof(createHost));
            _resolveRuntime = resolveRuntime ?? throw new ArgumentNullException(nameof(resolveRuntime));
            _validateRuntimeStart = validateRuntimeStart ?? throw new ArgumentNullException(nameof(validateRuntimeStart));
            _startRuntime = startRuntime ?? throw new ArgumentNullException(nameof(startRuntime));
            _resolveSnapshotProvider = resolveSnapshotProvider ?? throw new ArgumentNullException(nameof(resolveSnapshotProvider));
            _publishInitialSnapshot = publishInitialSnapshot ?? throw new ArgumentNullException(nameof(publishInitialSnapshot));
            _startTimer = startTimer ?? throw new ArgumentNullException(nameof(startTimer));
            _cleanup = cleanup ?? throw new ArgumentNullException(nameof(cleanup));
        }

        /// <summary>
        /// 每次返回一个包装当前可变状态的新上下文。
        /// </summary>
        public BattleHostLifecycleContext Context => new BattleHostLifecycleContext(_state);

        /// <summary>
        /// 跳过无效或重复启动；逐步创建并启动，勾选初始化后发布初始快照，最后启动定时器。
        /// 步骤异常转为失败结果；启动失败时执行清理，清理回调若抛出则继续传播。
        /// </summary>
        public BattleHostLifecycleResult Start(BattleHostStartContext context)
        {
            if (context == null)
            {
                return BattleHostLifecycleResult.Fail(BattleHostLifecycleErrorCode.InvalidContext, "Battle host start context is null.");
            }

            if (_state.Initialized)
            {
                return BattleHostLifecycleResult.Fail(BattleHostLifecycleErrorCode.AlreadyStarted, "Battle host is already started.");
            }

            var result = RunStep(context, _createHost, BattleHostLifecycleErrorCode.CreateHostFailed);
            if (!result.Succeeded)
            {
                return FailAndCleanup(result);
            }

            result = RunStep(context, _resolveRuntime, BattleHostLifecycleErrorCode.RuntimeNotResolved);
            if (!result.Succeeded)
            {
                return FailAndCleanup(result);
            }

            result = RunStep(context, _validateRuntimeStart, BattleHostLifecycleErrorCode.RuntimeNotReadyForStart);
            if (!result.Succeeded)
            {
                return FailAndCleanup(result);
            }

            result = RunStep(context, _startRuntime, BattleHostLifecycleErrorCode.StartRuntimeRejected);
            if (!result.Succeeded)
            {
                return FailAndCleanup(result);
            }

            result = RunStep(context, _resolveSnapshotProvider, BattleHostLifecycleErrorCode.SnapshotProviderNotResolved);
            if (!result.Succeeded)
            {
                return FailAndCleanup(result);
            }

            _state.Initialize(context.WorldId, context.BattleId, context.TickRate);

            result = RunStep(context, _publishInitialSnapshot, BattleHostLifecycleErrorCode.None);
            if (!result.Succeeded)
            {
                return FailAndCleanup(result);
            }

            result = RunTimerStep(context);
            if (!result.Succeeded)
            {
                _state.Reset();
                return FailAndCleanup(result);
            }

            return BattleHostLifecycleResult.Success();
        }

        /// <summary>
        /// 尝试清理后重置状态，不要求已启动；清理抛出时报告停止失败，不继续重置状态。
        /// </summary>
        public BattleHostLifecycleResult Stop()
        {
            try
            {
                _cleanup(BattleHostLifecycleErrorCode.None);
                _state.Reset();
                return BattleHostLifecycleResult.Success();
            }
            catch (Exception ex)
            {
                return BattleHostLifecycleResult.Fail(BattleHostLifecycleErrorCode.StopFailed, ex.Message);
            }
        }

        private BattleHostLifecycleResult RunStep(
            BattleHostStartContext context,
            BattleHostLifecycleStep step,
            BattleHostLifecycleErrorCode fallbackErrorCode)
        {
            try
            {
                var result = step(context);
                if (result.Succeeded || result.ErrorCode != BattleHostLifecycleErrorCode.None || fallbackErrorCode == BattleHostLifecycleErrorCode.None)
                {
                    return result;
                }

                return BattleHostLifecycleResult.Fail(fallbackErrorCode, result.Message);
            }
            catch (Exception ex)
            {
                return BattleHostLifecycleResult.Fail(fallbackErrorCode, ex.Message);
            }
        }

        private BattleHostLifecycleResult RunTimerStep(BattleHostStartContext context)
        {
            try
            {
                var result = _startTimer(context, context.TickInterval);
                if (result.Succeeded || result.ErrorCode != BattleHostLifecycleErrorCode.None)
                {
                    return result;
                }

                return BattleHostLifecycleResult.Fail(BattleHostLifecycleErrorCode.TimerStartFailed, result.Message);
            }
            catch (Exception ex)
            {
                return BattleHostLifecycleResult.Fail(BattleHostLifecycleErrorCode.TimerStartFailed, ex.Message);
            }
        }

        private BattleHostLifecycleResult FailAndCleanup(BattleHostLifecycleResult result)
        {
            _cleanup(result.ErrorCode);
            _state.Reset();
            return result;
        }
    }
}

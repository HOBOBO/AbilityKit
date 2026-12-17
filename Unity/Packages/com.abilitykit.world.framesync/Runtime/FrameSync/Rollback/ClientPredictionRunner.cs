using System;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 串联本地输入、世界步进、检查点捕获和摘要对账的轻量预测驱动。
    /// 对账发现差异时尝试恢复指定帧，并从下一帧重演至当前预测末帧。
    /// </summary>
    public sealed class ClientPredictionRunner
    {
        /// <summary>
        /// 接收回滚请求、恢复失败和重演完成诊断的可选同步回调。
        /// </summary>
        public Action<string> Log;

        private readonly IWorld _world;
        private readonly IWorldInputSink _inputSink;
        private readonly RollbackCoordinator _rollback;
        private readonly InputHistoryRingBuffer _inputs;
        private readonly ClientPredictionReconciler _reconciler;

        private float _fixedDelta;
        private Func<FrameIndex, WorldStateHash> _computeHash;

        /// <summary>
        /// 绑定世界、输入和历史，并向对账器追加回滚回调。
        /// 本类型不主动退订；调用方应一起管理驱动与对账器的生命周期。
        /// </summary>
        public ClientPredictionRunner(IWorld world, IWorldInputSink inputSink, RollbackCoordinator rollback, InputHistoryRingBuffer inputs, ClientPredictionReconciler reconciler)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _inputSink = inputSink ?? throw new ArgumentNullException(nameof(inputSink));
            _rollback = rollback ?? throw new ArgumentNullException(nameof(rollback));
            _inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            _reconciler = reconciler ?? throw new ArgumentNullException(nameof(reconciler));

            _reconciler.OnRollbackRequested += HandleRollbackRequested;
        }

        /// <summary>
        /// 获取最近一次完成预测步进及摘要记录的帧，重置后为零。
        /// </summary>
        public FrameIndex PredictedFrame { get; private set; }

        /// <summary>
        /// 按目标帧提交并保留输入，以秒为单位推进世界，再尝试存入检查点并记录摘要。
        /// 输入数组不复制；步长和摘要函数供后续重演复用。检查点存储失败不会阻止本方法继续计算摘要。
        /// </summary>
        public void TickPredicted(FrameIndex nextFrame, float fixedDelta, PlayerInputCommand[] inputs, Func<FrameIndex, WorldStateHash> computeHash)
        {
            if (computeHash == null) throw new ArgumentNullException(nameof(computeHash));

            _fixedDelta = fixedDelta;
            _computeHash = computeHash;

            inputs ??= Array.Empty<PlayerInputCommand>();

            _inputSink.Submit(nextFrame, inputs);
            _inputs.Store(nextFrame, inputs);

            _world.Tick(fixedDelta);

            _rollback.CaptureAndStore(nextFrame);

            var hash = _computeHash(nextFrame);
            _reconciler.RecordPredictedHash(nextFrame, hash);

            PredictedFrame = nextFrame;
        }

        /// <summary>
        /// 提交权威摘要触发同步对账；返回值只表示检测到差异，不表示恢复成功。
        /// </summary>
        public bool OnAuthoritativeStateHash(FrameIndex frame, WorldStateHash authoritative)
        {
            return _reconciler.OnAuthoritativeHash(frame, authoritative);
        }

        private void HandleRollbackRequested(FrameIndex rollbackFrame)
        {
            Log?.Invoke($"Rollback requested at frame={rollbackFrame.Value}");

            var ok = _rollback.TryRestore(rollbackFrame);
            if (!ok)
            {
                Log?.Invoke($"Rollback restore failed (no snapshot). frame={rollbackFrame.Value}");
                return;
            }

            var end = PredictedFrame;
            var replaySink = _inputSink as IWorldInputReplaySink;
            replaySink?.BeginReplay(rollbackFrame, end);
            try
            {
                for (int f = rollbackFrame.Value + 1; f <= end.Value; f++)
                {
                    var frame = new FrameIndex(f);
                    if (!_inputs.TryGet(frame, out var inputs))
                    {
                        inputs = Array.Empty<PlayerInputCommand>();
                    }

                    if (replaySink != null)
                    {
                        replaySink.Replay(frame, inputs);
                    }
                    else
                    {
                        _inputSink.Submit(frame, inputs);
                    }

                    var dt = _fixedDelta;
                    if (dt <= 0f)
                    {
                        throw new InvalidOperationException("ClientPredictionRunner fixedDelta is not set. Call TickPredicted at least once before rollback.");
                    }
                    _world.Tick(dt);
                    _rollback.CaptureAndStore(frame);

                    if (_computeHash != null)
                    {
                        var hash = _computeHash(frame);
                        _reconciler.RecordPredictedHash(frame, hash);
                    }
                }
            }
            finally
            {
                replaySink?.EndReplay();
            }

            Log?.Invoke($"Rollback replay finished. toFrame={end.Value}");
        }

        /// <summary>
        /// 重置预测帧并清空输入、检查点和摘要历史；不会重建世界、解除对账回调或擦除恢复下界。
        /// </summary>
        public void Reset()
        {
            PredictedFrame = new FrameIndex(0);
            _inputs.Clear();
            _rollback.ClearHistory();
            _reconciler.Clear();
        }
    }
}

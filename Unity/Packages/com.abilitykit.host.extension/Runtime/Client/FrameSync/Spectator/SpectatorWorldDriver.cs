using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Logging;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Runtime;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.Spectator
{
    /// <summary>
    /// 消费调用方提供的帧同步权威输入并推进本地观战世界，不发送本地输入、预测或对账。
    /// 支持缓冲逐帧输入的入口和逐帧消费权威结算记录的入口；网络请求由调用方负责。
    /// 调用方须串行推进，且在更换世界之前释放原世界。
    /// </summary>
    public sealed class SpectatorWorldDriver : IDisposable
    {
        private IWorld? _world;
        private IWorldInputSink? _inputSink;
        private IWorldSettledTimelineSink? _settledSink;
        private IConsumableRemoteFrameSource<WorldSettledInputFrame>? _settledSource;
        private bool _settledFaulted;
        private ulong _worldId;
        private int _tickRate = 30;
        private int _currentFrame;
        private float _fixedDelta;
        private bool _initialized;

        /*
         * 逐帧输入入口不等待额外缓冲延迟；权威结算记录入口不使用此缓冲。
         */
        private FrameJitterBuffer<PlayerInputCommand[]>? _jitterBuffer;

        /// <summary>
        /// 最近推进到的观战帧；普通初始化设为负一，结算初始化设为零。
        /// </summary>
        public int CurrentFrame => _currentFrame;

        /// <summary>
        /// 是否已设置初始化标志且持有世界，不反映输入供给或结算故障状态。
        /// </summary>
        public bool IsReady => _initialized && _world != null;

        /// <summary>
        /// 返回当前持有的世界引用；调用方只借用，不应自行释放。
        /// </summary>
        public IWorld? World => _world;

        /// <summary>
        /// 接收工厂返回的已初始化世界并接管释放，不调用世界初始化方法。
        /// 非正帧率使用每秒三十帧；不得用此入口覆盖尚未释放的旧世界。
        /// </summary>
        public void Initialize(ulong worldId, int tickRate, Func<IWorld> worldFactory)
        {
            if (worldFactory == null) throw new ArgumentNullException(nameof(worldFactory));

            _worldId = worldId;
            _tickRate = tickRate > 0 ? tickRate : 30;
            _fixedDelta = 1.0f / _tickRate;
            _currentFrame = -1;

            _world = worldFactory();
            _inputSink = _world.Services.TryResolve<IWorldInputSink>(out var sink) ? sink : null;

            /*
             * 普通逐帧输入链允许缓冲按默认规则填充缺失帧，结算记录链不会填充。
             */
            _jitterBuffer = new FrameJitterBuffer<PlayerInputCommand[]>(
                delayFrames: 0,
                MissingFrameMode.FillDefault,
                missingFrameFactory: () => Array.Empty<PlayerInputCommand>());

            _initialized = true;
            Log.Info(
                $"[SpectatorWorldDriver] Initialized. WorldId={worldId} TickRate={tickRate}");
        }

        /// <summary>
        /// 从新建世界的帧零边界消费权威记录；调用方须先验证帧零，缺帧时不会填空帧。
        /// 绑定失败会传播异常，工厂已交出的世界仍需调用方通过驱动器释放。
        /// </summary>
        public void InitializeSettled(ulong worldId, int tickRate, Func<IWorld> worldFactory,
            IConsumableRemoteFrameSource<WorldSettledInputFrame> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            Initialize(worldId, tickRate, worldFactory);
            _settledSink = _inputSink as IWorldSettledTimelineSink ??
                throw new InvalidOperationException("The spectator world does not support settled inputs.");
            _settledSink.BindSettledTimeline();
            _settledSource = source;
            _currentFrame = 0;
        }

        /// <summary>
        /// 向普通观战缓冲提供一帧输入；未初始化时忽略，不为结算记录源补数据。
        /// </summary>
        public void FeedFrameInputs(int frame, PlayerInputCommand[] inputs)
        {
            if (!_initialized || _jitterBuffer == null) return;

            _jitterBuffer.Add(frame, inputs ?? Array.Empty<PlayerInputCommand>());
        }

        /// <summary>
        /// 按载荷起始帧把批次加入普通观战缓冲，不核对世界标识或立即步进。
        /// </summary>
        public void FeedCatchUpPayload(in FrameSyncCatchUpPayload payload)
        {
            if (!_initialized || _jitterBuffer == null) return;

            if (payload.Inputs is { Length: > 0 })
            {
                var startFrame = payload.StartFrame.Value;
                for (var i = 0; i < payload.Inputs.Length; i++)
                {
                    _jitterBuffer.Add(startFrame + i, payload.Inputs[i]);
                }
            }
        }

        /// <summary>
        /// 尝试推进一帧；未就绪、没有可消费输入或结算链已故障时返回假。
        /// 结算路径的执行或提交异常会传播并阻断后续推进，不撤回本帧已执行操作。
        /// </summary>
        public bool TryTick()
        {
            if (_settledSource != null) return TryTickSettled(_settledSource);
            if (!_initialized || _world == null || _jitterBuffer == null)
                return false;

            var nextFrame = _currentFrame + 1;

            if (!_jitterBuffer.TryConsume(nextFrame, out var commands))
                return false;

            if (_inputSink != null && commands is { Length: > 0 })
            {
                _inputSink.Submit(new FrameIndex(nextFrame), commands);
            }

            _world.Tick(_fixedDelta);
            _currentFrame = nextFrame;
            return true;
        }

        private bool TryTickSettled(IConsumableRemoteFrameSource<WorldSettledInputFrame> source)
        {
            if (_settledFaulted || _world == null || _settledSink == null ||
                !source.TryGet(_currentFrame + 1, out var record)) return false;

            try
            {
                _world.Services.TryResolve<IWorldFrameGuard>(out var guard);
                if (guard?.CanAdvance == false)
                    throw new InvalidOperationException("The spectator world cannot advance the settled record.");

                var update = _settledSink.PrepareSettledFrame(record);
                _settledSink.ExecuteSettledInputs(record.Frame, record.ExecutedInputs);
                _world.Tick(_fixedDelta);
                if (update is IWorldSettledRestoreBoundary boundary) boundary.ValidateCompletedFrame();
                if (guard?.CanCommit == false || !source.TryConsume(record.Frame.Value, out var consumed) ||
                    !ReferenceEquals(record, consumed))
                    throw new InvalidOperationException("The spectator world cannot commit the settled record.");

                update.Commit();
                _currentFrame = record.Frame.Value;
                return true;
            }
            catch
            {
                _settledFaulted = true;
                throw;
            }
        }

        /// <summary>
        /// 批量追帧到目标帧（调用方已通过 FeedCatchUpPayload 或 FeedFrameInputs 投喂输入）。
        /// 受 stepsBudget 限制，防止单帧卡死。
        /// </summary>
        /// <param name="targetFrame">目标帧号。</param>
        /// <param name="stepsBudget">单次调用最大推进帧数。</param>
        /// <returns>实际推进到的帧号。</returns>
        public int CatchUpTo(int targetFrame, int stepsBudget = 600)
        {
            if (!_initialized || _world == null)
                return _currentFrame;

            var steps = 0;
            while (steps < stepsBudget && _currentFrame < targetFrame)
            {
                if (!TryTick())
                    break;

                steps++;
            }

            Log.Info(
                $"[SpectatorWorldDriver] CatchUp complete. TargetFrame={targetFrame} " +
                $"ReachedFrame={_currentFrame} Steps={steps}");

            return _currentFrame;
        }

        /// <summary>
        /// 释放当前持有的世界，成功后清空驱动状态；世界释放异常会传播且保留原引用。
        /// </summary>
        public void Dispose()
        {
            var world = _world;
            if (world == null)
            {
                ResetState();
                return;
            }

            world.Dispose();
            if (ReferenceEquals(_world, world))
            {
                ResetState();
            }
        }

        private void ResetState()
        {
            _world = null;
            _inputSink = null;
            _settledSink = null;
            _settledSource = null;
            _settledFaulted = false;
            _jitterBuffer = null;
            _initialized = false;
            _currentFrame = -1;
        }
    }
}

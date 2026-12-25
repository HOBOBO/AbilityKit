using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbilityKit.Core.Logging;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;
using AbilityKit.Protocol.Moba.GatewayTimeSync;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 本地验收专用：只在原派发器正在执行的回调内读取其排队区间，不改变回调线程和顺序。
    /// </summary>
    internal sealed class StateSyncDispatchTrace : IDispatcher
    {
        [ThreadStatic] private static (StateSyncDispatchTrace Owner, long Posted, long Started) _current;
        private readonly IDispatcher _inner;
        private readonly System.Collections.Concurrent.ConcurrentQueue<object> _samples = new();

        internal StateSyncDispatchTrace(IDispatcher inner) => _inner = inner;

        /// <summary>
        /// 回调嵌套或异常退出时恢复外层区间。
        /// </summary>
        public void Post(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            var posted = Stopwatch.GetTimestamp();
            _inner.Post(() =>
            {
                var previous = _current;
                _current = (this, posted, Stopwatch.GetTimestamp());
                try { action(); }
                finally { _current = previous; }
            });
        }

        internal (long Posted, long Started, long Ready) Capture(long ready) =>
            ReferenceEquals(_current.Owner, this) ? (_current.Posted, _current.Started, ready) : default;

        internal void Publish(object sample)
        {
            if (_samples.Count < 128) _samples.Enqueue(sample);
        }

        internal bool TryRead(out object sample) => _samples.TryDequeue(out sample);
    }

    /// <summary>
    /// 正式状态同步输入与单次 Update 预算接点。复用现有候选的账本，
    /// 重演从不调用设备采样或网络提交；离线固定步入口保持独立。
    /// </summary>
    internal sealed partial class AuthoritativeStateRecoveryRuntime
    {
        internal Func<Guid, long, int, long, Action> BeginMoveTrace { get; set; }
        internal bool ExperimentStartLast { get; set; }
        internal int DeferredMoveStarts { get; private set; }
        internal int StartPrefixTicks { get; private set; }
        /// <summary>
        /// 网络装配未完成时撤下本次绑定，不遗留半装配候选或独占 HUD 路由。
        /// </summary>
        internal void RetireFailedNetworkBinding(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session)
        {
            if (ReferenceEquals(session, HostedBattleCast)) RetireLocalCast();
        }

        internal void BindNetworkHudBattleInput(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in LocalStateSyncPredictionClock.Options options, NetworkTransport transport,
            string battleId, string roomId, int negotiatedVersion, IDispatcher dispatcher)
        {
            var binding = _localBinding;
            if (session == null || binding == null || !ReferenceEquals(session, HostedBattleCast) ||
                _context == null || !_context.Plan.UsesStateSyncAuthority || _context.Plan.RunModeOptions.EnableInputReplay ||
                binding.NetworkFingerprint == null || binding.Clock != null)
                throw new InvalidOperationException("网络 HUD 只能显式绑定当前已协商的状态同步配方。");
            var input = _context.InputRuntime;
            if (input.StateSyncSubmission != null) throw new InvalidOperationException("状态同步已有网络输入路由。");
            var route = new StateSyncNetworkBattleInput(_context, transport, session, battleId, roomId,
                negotiatedVersion, binding.FirstSlot, binding.SecondSlot,
                () => ReferenceEquals(binding, _localBinding) && _operation.IsCurrent(binding.Scope.Generation) &&
                    binding.NetworkInputFailure == null && !binding.ReplacementTarget.HasValue,
                dispatcher, failure =>
                {
                    binding.NetworkInputFailure = failure;
                    session.Suspend();
                    if (failure is StateSyncNetworkBattleInput.InputGapException && binding.RebindNetworkHud != null &&
                        ReferenceEquals(binding, _localBinding) && !_operation.ConnectionRecoveryPending)
                    {
                        if (failure.InnerException is TimeoutException timeout)
                            Log.Warning($"[StateSync] {failure.Message} {timeout.Message}");
                        else Log.Warning($"[StateSync] {failure.Message}");
                        binding.RenewProducer();
                        return;
                    }
                    Log.Exception(failure, "状态同步输入提交失败，保留原账本等待权威终结。");
                });
            route.BeginMoveTrace = BeginMoveTrace;
            binding.RenewProducer = () => _ = RenewInputProducerAsync(binding, transport, dispatcher);
            BindNetworkBattleInput(session, in options, route.Read, route.Send, route.Capture);
            session.DeferNetworkCandidate = true;
            binding.CanPlaceStartLast = route.CanPlaceStartLast;
            var previousUnbind = binding.UnbindInput;
            Func<AbilityKit.Ability.Host.PlayerInputCommand, AbilityKit.Ability.Host.PlayerId,
                AbilityKit.Ability.World.Abstractions.WorldId, bool> submission = route.SubmitAuthority;
            binding.UnbindInput = () =>
            {
                route.Retire();
                if (input.StateSyncSubmission == submission)
                {
                    input.StateSyncSubmission = null;
                    input.SetHostedStateSyncHud(false);
                }
                previousUnbind?.Invoke();
            };
            input.StateSyncSubmission = submission;
            input.SetHostedStateSyncHud(true);
        }

        internal void SetNetworkHudRebind(Action<LocalStateSyncCastScope> rebind)
        {
            if (_localBinding?.NetworkFingerprint == null || _localBinding.Clock == null)
                throw new InvalidOperationException("只能为已装配的网络 HUD 注册恢复入口。");
            _localBinding.RebindNetworkHud = rebind ?? throw new ArgumentNullException(nameof(rebind));
        }

        private async System.Threading.Tasks.Task RenewInputProducerAsync(LocalPredictionBinding binding,
            NetworkTransport transport, IDispatcher dispatcher)
        {
            Guid producer = default;
            Exception error = null;
            try
            {
                producer = await transport.RecoverScopedStateSyncInputAsync(binding.Scope.InputGeneration,
                    TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (Exception failure) { error = failure; }
            dispatcher.Post(() =>
            {
                if (!ReferenceEquals(binding, _localBinding) || !_operation.IsCurrent(binding.Scope.Generation) ||
                    _operation.ConnectionRecoveryPending || !ReferenceEquals(transport, _replication.Transport)) return;
                if (error != null)
                {
                    Log.Exception(error, "状态同步输入换代失败，保持预测暂停。");
                    return;
                }
                if (transport.Options.StateSyncInputGeneration != producer || !transport.IsAuthenticated) return;
                binding.AwaitingProducer = producer;
                FailSnapshotApplication(_replication.SnapshotAdmission?.LastAcceptedFrame ?? 0, "input-generation-replaced");
            });
        }

        private void TryBeginActorReplacement(in GatewayStateSyncSnapshot snapshot, in GatewayStateSyncSnapshot materialized)
        {
            var binding = _localBinding;
            if (binding?.RebindNetworkHud == null || binding.RenewProducer == null ||
                HostedBattleCast?.MovementEnabled != true || binding.NetworkInputFailure != null ||
                binding.ReplacementTarget.HasValue || _operation.ConnectionRecoveryPending ||
                _replication.PendingStateImport || !snapshot.UsesFixedBaseline ||
                _context.LocalActorId <= binding.Scope.ActorId ||
                _replication.Transport?.Options.StateSyncInputGeneration != binding.Scope.InputGeneration ||
                _context.ResolveLocalControlPlayerId() != binding.Scope.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture)) return;
            var version = _context.GetActorEntityVersion(_context.LocalActorId);
            if (version != 1) return;
            var next = new LocalStateSyncCastScope(_operation.Generation, snapshot.WorldId,
                snapshot.StateStreamGeneration, binding.Scope.InputGeneration, binding.Scope.PlayerId,
                _context.LocalActorId, version);
            if (!binding.Scope.AllowsActorReplacement(in next) ||
                !TryGetCommittedCastOwner(in materialized, in next, out _) ||
                !((BattleAuthoritativeWorldRecoveryPort)_worldRecovery).MatchesLocalCastActor(in next) ||
                materialized.Actors.Any(actor => actor.ActorId == binding.Scope.ActorId)) return;
            binding.ReplacementTarget = next;
            binding.Suspend();
            if (ReferenceEquals(binding, _localBinding) && _operation.IsCurrent(next.Generation) &&
                !_operation.ConnectionRecoveryPending) binding.RenewProducer();
        }

        private void TryRebindNetworkHud(in GatewayStateSyncSnapshot snapshot, in GatewayStateSyncSnapshot materialized)
        {
            var binding = _localBinding;
            if (binding?.RebindNetworkHud == null || binding.AwaitingProducer == Guid.Empty ||
                !snapshot.IsFullSnapshot || !snapshot.UsesFixedBaseline ||
                !TryGetNetworkCastScope(out var scope) || scope.InputGeneration != binding.AwaitingProducer ||
                scope.PlayerId != binding.Scope.PlayerId || scope.WorldId != binding.Scope.WorldId ||
                CommittedSkillRecovery?.TerminalThrough != 0) return;
            if (binding.ReplacementTarget is { } target &&
                (!target.AcceptsReplacementBaseline(in scope, binding.AwaitingProducer, snapshot.IsFullSnapshot,
                    CommittedSkillRecovery.Value.TerminalThrough) ||
                 !TryGetCommittedCastOwner(in materialized, in scope, out _) ||
                 !((BattleAuthoritativeWorldRecoveryPort)_worldRecovery).MatchesLocalCastActor(in scope) ||
                 materialized.Actors.Any(actor => actor.ActorId == binding.Scope.ActorId))) return;
            var rebind = binding.RebindNetworkHud;
            RetireLocalCast();
            if (!_operation.IsCurrent(scope.Generation) || _localBinding != null || _operation.ConnectionRecoveryPending) return;
            try { rebind(scope); }
            catch (Exception failure) { Log.Exception(failure, "新代预测装配失败，保留权威状态。"); }
        }

        internal void BindNetworkBattleInput(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in LocalStateSyncPredictionClock.Options options,
            Func<int, long, IReadOnlyList<LocalStateSyncTickCommand>> readInput,
            Action<LocalStateSyncTickInputs> sendInput, Action<bool> captureInput = null)
        {
            if (session == null || !ReferenceEquals(session, HostedBattleCast) || _localBinding.Clock != null ||
                _localBinding.NetworkFingerprint == null || !_operation.IsCurrent(session.Scope.Generation))
                throw new InvalidOperationException("正式输入需要当前已协商的状态同步候选绑定。");
            if (readInput == null) throw new ArgumentNullException(nameof(readInput));
            if (sendInput == null) throw new ArgumentNullException(nameof(sendInput));
            var boundSeconds = _timingClock.NowSeconds;
            if (double.IsNaN(boundSeconds) || double.IsInfinity(boundSeconds) || boundSeconds < 0)
                throw new InvalidOperationException("网络预测装配需要有效的本地单调时间。");
            var scope = session.Scope;
            _localBinding.Clock = new LocalStateSyncPredictionClock(in scope, in options);
            _localBinding.ClockBoundSeconds = boundSeconds;
            _localBinding.ReadNetworkInput = readInput;
            _localBinding.SendNetworkInput = sendInput;
            _localBinding.CaptureNetworkInput = captureInput;
            /* 不把 B0 诊断缓存倒灌为正式锚点；只接纳装配后的成功提交。 */
            session.Suspend();
        }

        private void ObservePredictionClockSnapshot(int generation, in GatewayStateSyncSnapshot snapshot, double received)
        {
            var binding = _localBinding;
            if (binding?.Clock == null || binding.Scope.Generation != generation ||
                snapshot.WorldId != binding.Scope.WorldId || snapshot.StateStreamGeneration != binding.Scope.Stream ||
                !snapshot.UsesFixedBaseline) return;
            var scope = binding.Scope;
            binding.Clock.ObserveSnapshot(in scope, snapshot.SnapshotId, snapshot.Frame, received);
        }

        internal void ObserveNetworkPredictionRoundTrip(long sample, double rttSeconds, double sampledSeconds,
            double startedSeconds, double observedSeconds = double.NaN)
        {
            var binding = _localBinding;
            if (binding?.Clock == null || !_operation.IsCurrent(binding.Scope.Generation) ||
                double.IsNaN(startedSeconds) || double.IsInfinity(startedSeconds) ||
                startedSeconds < binding.ClockBoundSeconds || startedSeconds > sampledSeconds) return;
            var scope = binding.Scope;
            binding.Clock.ObserveRoundTrip(in scope, sample, rttSeconds, sampledSeconds, startedSeconds, observedSeconds);
        }

        internal LocalStateSyncPredictionClock.Decision? NetworkPredictionClock => _localBinding?.Clock?.LastDecision;
        internal bool HasNetworkPredictionBinding => _localBinding?.Clock != null;
        internal bool NetworkPredictionPaused { get; private set; }
        internal double? NetworkRttSeconds => _localBinding?.RoundTripSource?.Estimate is { HasClockSync: true } estimate
            ? estimate.RttSecondsEwma : (double?)null;

        internal void SetNetworkPredictionPaused(bool paused)
        {
            NetworkPredictionPaused = paused;
            if (paused) HostedBattleCast?.Suspend();
        }
#if UNITY_EDITOR
        internal event Action NetworkHudInputSampling;
        internal event Action NetworkCandidatePublished;
#endif

        /// <summary>
        /// 最近一次成功封存的非空网络批次在消费点的只读事实，随绑定退役清空。
        /// 不回写时钟、不保留输入内容，也不代表网络发送或权威终结成功。
        /// </summary>
        internal (int Tick, long Sequence, int Count, bool AuthorityOnly, bool HadPrediction,
            bool CommandBarrier, LocalStateSyncPredictionClock.Decision Clock,
            LocalStateSyncPredictionClock.Timing? Budget)? NetworkPredictionInput =>
            _localBinding?.LastNetworkInput;

        /// <summary>
        /// 显式测量时的最近一次 Update 消费预算；随绑定退役清空，不参与预测准入。
        /// </summary>
        internal LocalStateSyncPredictionClock.Timing? NetworkPredictionBudget => _localBinding?.LastNetworkBudget;

        /// <summary>
        /// 显式开启 MeasureRecovery 后保存最近一次网络候选交付的阶段计时。
        /// 与快照入口的时间差仅覆盖宿主内处理，不代表传输队列等待或端到端延迟。
        /// </summary>
        internal (long SnapshotId, int Tick, double StartedSeconds, double CompletedSeconds,
            long Decode, long Adopt, long Total, long AllocatedBytes, int Gc0, int Gc1, int Gc2,
            LocalStateSyncCastResult? Result)? NetworkPredictionRecovery => _localBinding?.LastNetworkRecovery;

        /// <summary>
        /// RTT 采样与当前预测绑定同生共死，使用正式战斗连接的原请求通道。
        /// 房间准备时钟可能已停止，不能作为战斗阶段的持续采样源。
        /// </summary>
        internal void BindNetworkPredictionRoundTripSource(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            IGatewayClockCapability client, in BattleStartPlanTimeSyncOptions options)
        {
            var binding = _localBinding;
            if (binding?.Clock == null || !ReferenceEquals(session, HostedBattleCast) || binding.RoundTripSource != null)
                throw new InvalidOperationException("RTT 采样需要当前已装配的网络预测绑定。");
            var source = new GatewayClockSynchronizer();
            binding.RoundTripSource = source;
            var observer = (client as StateSyncBattleClockClient)?.SampleObserver;
            try { source.Start(client, in options, observer, null); }
            catch { binding.RoundTripSource = null; source.Dispose(); throw; }
        }

        /// <summary>
        /// 复用战斗传输的请求分配器和网络调节管线，只适配既有时间协议。
        /// 不创建第二个连接或请求会话，也不接管共享传输的生命周期。
        /// </summary>
        internal sealed class StateSyncBattleClockClient : IGatewayClockCapability
        {
            private readonly NetworkTransport _transport;
            private readonly StateSyncDispatchTrace _trace;
            private (long Sent, long Posted, long Started, long Ready, uint OpCode) _pending;
            internal Action<GatewayTimeSyncEwma, GatewayTimeSyncRuntimeOptions> SampleObserver { get; }

            internal StateSyncBattleClockClient(NetworkTransport transport, StateSyncDispatchTrace trace = null)
            {
                _transport = transport ?? throw new ArgumentNullException(nameof(transport));
                _trace = trace;
                if (trace != null) SampleObserver = PublishSample;
            }

            private void PublishSample(GatewayTimeSyncEwma estimate, GatewayTimeSyncRuntimeOptions options)
            {
                var timing = _pending;
                _pending = default;
                var frequency = (double)Stopwatch.Frequency;
                var valid = timing.Sent > 0 && timing.Sent / frequency == estimate.SampleStartedSeconds &&
                    timing.Sent <= timing.Posted && timing.Posted <= timing.Started && timing.Started <= timing.Ready &&
                    timing.Ready / frequency <= estimate.SampleReceivedSeconds;
                _trace.Publish(new
                {
                    estimate.Samples, estimate.SampleStartedSeconds, estimate.SampleReceivedSeconds,
                    estimate.RttSecondsEwma, options.Alpha,
                    clockOpCode = timing.OpCode,
                    postedSeconds = valid ? timing.Posted / frequency : (double?)null,
                    startedSeconds = valid ? timing.Started / frequency : (double?)null,
                    readySeconds = valid ? timing.Ready / frequency : (double?)null,
                    queueSeconds = valid ? (timing.Started - timing.Posted) / frequency : (double?)null
                });
            }

            /// <summary>
            /// 时钟循环串行请求；只有回显匹配且完成解析的请求才向本轮发布回调提供派发区间。
            /// </summary>
            public async Task<GatewayTimeSyncResult> TimeSyncAsync(uint timeSyncOpCode, long clientSendTicks,
                TimeSpan? timeout = null, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var request = new WireTimeSyncReq(clientSendTicks);
                var payload = WireTimeSyncBinary.Serialize(in request).ToArray();
                var deadline = timeout ?? TimeSpan.FromSeconds(2);
                (long Posted, long Started, long Ready) timing = default;
                var response = await (_trace == null
                    ? _transport.SendBattleRecoveryRequestAsync(timeSyncOpCode, payload, deadline)
                    : _transport.SendBattleRecoveryRequestAsync(timeSyncOpCode, payload, deadline,
                        ready => timing = _trace.Capture(ready))).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var wire = WireTimeSyncBinary.DeserializeTimeSyncRes(new ArraySegment<byte>(response));
                if (_trace != null)
                    _pending = wire.ClientSendTicks == clientSendTicks
                        ? (clientSendTicks, timing.Posted, timing.Started, timing.Ready, timeSyncOpCode) : default;
                return new GatewayTimeSyncResult(wire.ClientSendTicks, wire.ServerNowTicks, wire.ServerTickFrequency);
            }
        }

        /// <summary>
        /// 每个渲染 Update 调用一次，不能放到共享循环的每个固定步中。
        /// 零步数只采样未编号手势；不可用时沿原权威账本提交，重演不读取设备。
        /// </summary>
        internal void TickNetworkBattleCastUpdate()
        {
            var binding = _localBinding;
            var session = HostedBattleCast;
            if (binding?.Clock == null || session == null || binding.ReplacementTarget.HasValue ||
                !_operation.IsCurrent(binding.Scope.Generation)) return;
            var sample = binding.RoundTripSource?.Estimate ?? default;
            var nowSeconds = _timingClock.NowSeconds;
            if (sample.HasClockSync)
                ObserveNetworkPredictionRoundTrip(sample.Samples, sample.RttSecondsEwma,
                    sample.SampleReceivedSeconds, sample.SampleStartedSeconds, nowSeconds);
            var decision = binding.Clock.Evaluate(nowSeconds, session.ClockTick);
            if (!NetworkPredictionPaused && session.DeferredRevision is { } revision && decision.Available && binding.NetworkInputFailure == null)
            {
                if (CommittedTiming is { } committed && committed.SnapshotId == revision &&
                    committed.Generation == binding.Scope.Generation && committed.Stream == binding.Scope.Stream &&
                    !_operation.ConnectionRecoveryPending && !_replication.PendingStateImport)
                {
                    var result = session.RestoreDeferred(revision);
                    if (!IsCurrent() || result == LocalStateSyncCastResult.Ignored) return;
#if UNITY_EDITOR
                    if (result == LocalStateSyncCastResult.Published) NetworkCandidatePublished?.Invoke();
                    if (!IsCurrent()) return;
#endif
                    nowSeconds = _timingClock.NowSeconds;
                    decision = binding.Clock.Evaluate(nowSeconds, session.ClockTick);
                }
                else session.Suspend();
            }
            var budget = session.MeasureRecovery ? binding.Clock.ReadTiming(nowSeconds) : null;
            binding.LastNetworkBudget = budget;
            session.UsageTrace?.Record(binding.NetworkInputFailure != null ? "Update:InputFailure" :
                !decision.Available ? "Update:" + decision.Reason :
                decision.Steps == 0 ? "Update:NoSteps" : "Update:Ready", session.ClockTick);
            if (!decision.Available || binding.NetworkInputFailure != null) session.Suspend();
            var canSubmit = IsCurrent() && session.HasBaseline && !_operation.ConnectionRecoveryPending &&
                !_replication.PendingStateImport && _context?.CanSubmitGameplayInput == true && session.ClockTick != int.MaxValue &&
                binding.NetworkInputFailure == null;
            var tick = session.ClockTick + 1;
            try
            {
                if (!canSubmit) session.UsageTrace?.Record("Update:CannotSubmit", session.ClockTick);
#if UNITY_EDITOR
                if (canSubmit && decision.Available && decision.Steps > 0) NetworkHudInputSampling?.Invoke();
#endif
                binding.CaptureNetworkInput?.Invoke(canSubmit);
                if (!canSubmit || !IsCurrent() || decision.Available && decision.Steps == 0) return;
                var prefix = 0;
                var previousSequence = session.LastInputSequence;
                if (ExperimentStartLast && decision.Available && decision.Steps > 1 && session.HasPrediction && !session.HasInputBarrier &&
                    session.MovementEnabled && session.RemainingInputCapacity >= LocalStateSyncTickInputs.Limit &&
                    binding.LastAdvancedSequence == previousSequence &&
                    binding.CanPlaceStartLast?.Invoke(previousSequence) == true &&
                    (long)tick + decision.Steps - 1 <= decision.TargetTick)
                {
                    while (prefix < decision.Steps - 1 && session.HasPrediction)
                    {
                        if (!session.Advance(tick, null)) throw new InvalidOperationException("状态同步起步前补步失败。");
                        if (!IsCurrent() || session.ClockTick != tick || session.LastInputSequence != previousSequence) return;
                        prefix++;
                        tick++;
                    }
                }
                /* 预留整批容量后才消费手势；背压仍允许空 Tick，终结后自动恢复采样。 */
                var commands = session.RemainingInputCapacity >= LocalStateSyncTickInputs.Limit
                    ? binding.ReadNetworkInput(tick, session.LastInputSequence)
                    : Array.Empty<LocalStateSyncTickCommand>();
                if (!IsCurrent() || session.ClockTick != tick - 1) return;
                var scope = session.Scope;
                if (!LocalStateSyncTickInputs.TrySeal(in scope, tick, commands, session.LastInputSequence,
                        session.MovementEnabled, out var batch))
                    throw new InvalidOperationException("状态同步宿主输入批次未通过封存预检。");
                var advance = !NetworkPredictionPaused && decision.Available && decision.Steps > 0;
                var hadPrediction = session.HasPrediction;
                if (advance ? !session.AdvanceBatch(in scope, tick, batch) :
                    batch.Count > 0 && !session.RecordAuthorityInputs(in scope, tick, batch))
                    throw new InvalidOperationException("状态同步输入超过原账本容量或生命周期已改变。");
                if (!IsCurrent()) return;
                if (batch.Count > 0)
                    binding.LastNetworkInput = (tick, session.LastInputSequence, batch.Count, !advance,
                        hadPrediction, batch.HasBarrier, decision, budget);
                if (batch.Count > 0) binding.SendNetworkInput(batch);
                if (!IsCurrent() || binding.NetworkInputFailure != null) return;
                if (ExperimentStartLast && batch.Count > 0)
                    binding.LastAdvancedSequence = advance && batch.Count == 1 && batch.IsDirectionOnly && !batch.HasBarrier
                        ? batch[0].Sequence : 0;
                if (prefix > 0 && batch.Count == 1 && batch.IsDirectionOnly && !batch.HasBarrier)
                {
                    DeferredMoveStarts++;
                    StartPrefixTicks += prefix;
                }
                for (var step = prefix + 1; advance && step < decision.Steps; step++)
                {
                    if (session.ClockTick == int.MaxValue || !session.Advance(session.ClockTick + 1, null))
                        throw new InvalidOperationException("状态同步空 Tick 推进失败。");
                    if (!IsCurrent()) return;
                }
            }
            catch (Exception failure)
            {
                Log.Exception(failure, "正式状态同步输入接点失败，保留原账本并暂停本绑定。");
                if (IsCurrent())
                {
                    binding.NetworkInputFailure = failure;
                    session.Suspend();
                }
            }

            bool IsCurrent() => ReferenceEquals(binding, _localBinding) &&
                _operation.IsCurrent(binding.Scope.Generation) && ReferenceEquals(session, HostedBattleCast);
        }
    }
}

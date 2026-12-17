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

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 正式状态同步输入与单次 Update 预算接点。复用现有候选的账本，
    /// 重演从不调用设备采样或网络提交；离线固定步入口保持独立。
    /// </summary>
    internal sealed partial class AuthoritativeStateRecoveryRuntime
    {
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
                    binding.NetworkInputFailure == null,
                dispatcher, failure =>
                {
                    binding.NetworkInputFailure = failure;
                    session.Suspend();
                    Log.Exception(failure, "状态同步输入提交失败，保留原账本等待权威终结。");
                });
            BindNetworkBattleInput(session, in options, route.Read, route.Send);
            var previousUnbind = binding.UnbindInput;
            Func<AbilityKit.Ability.Host.PlayerInputCommand, AbilityKit.Ability.Host.PlayerId,
                AbilityKit.Ability.World.Abstractions.WorldId, bool> submission = route.SubmitAuthority;
            binding.UnbindInput = () =>
            {
                if (input.StateSyncSubmission == submission) input.StateSyncSubmission = null;
                input.SetHostedStateSyncHud(false);
                previousUnbind?.Invoke();
            };
            input.StateSyncSubmission = submission;
            input.SetHostedStateSyncHud(true);
        }

        internal void BindNetworkBattleInput(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in LocalStateSyncPredictionClock.Options options,
            Func<int, long, IReadOnlyList<LocalStateSyncTickCommand>> readInput,
            Action<LocalStateSyncTickInputs> sendInput)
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
            double startedSeconds)
        {
            var binding = _localBinding;
            if (binding?.Clock == null || !_operation.IsCurrent(binding.Scope.Generation) ||
                double.IsNaN(startedSeconds) || double.IsInfinity(startedSeconds) ||
                startedSeconds < binding.ClockBoundSeconds || startedSeconds > sampledSeconds) return;
            var scope = binding.Scope;
            binding.Clock.ObserveRoundTrip(in scope, sample, rttSeconds, sampledSeconds);
        }

        internal LocalStateSyncPredictionClock.Decision? NetworkPredictionClock => _localBinding?.Clock?.LastDecision;

        /// <summary>
        /// 最近一次成功封存的非空网络批次在消费点的只读事实，随绑定退役清空。
        /// 不回写时钟、不保留输入内容，也不代表网络发送或权威终结成功。
        /// </summary>
        internal (int Tick, long Sequence, int Count, bool AuthorityOnly, bool HadPrediction,
            bool CommandBarrier, LocalStateSyncPredictionClock.Decision Clock)? NetworkPredictionInput =>
            _localBinding?.LastNetworkInput;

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
            try { source.Start(client, in options, null, null); }
            catch { binding.RoundTripSource = null; source.Dispose(); throw; }
        }

        /// <summary>
        /// 复用战斗传输的请求分配器和网络调节管线，只适配既有时间协议。
        /// 不创建第二个连接或请求会话，也不接管共享传输的生命周期。
        /// </summary>
        internal sealed class StateSyncBattleClockClient : IGatewayClockCapability
        {
            private readonly NetworkTransport _transport;
            internal StateSyncBattleClockClient(NetworkTransport transport) =>
                _transport = transport ?? throw new ArgumentNullException(nameof(transport));

            public async Task<GatewayTimeSyncResult> TimeSyncAsync(uint timeSyncOpCode, long clientSendTicks,
                TimeSpan? timeout = null, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var request = new WireTimeSyncReq(clientSendTicks);
                var response = await _transport.SendBattleRecoveryRequestAsync(timeSyncOpCode,
                    WireTimeSyncBinary.Serialize(in request).ToArray(), timeout ?? TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var wire = WireTimeSyncBinary.DeserializeTimeSyncRes(new ArraySegment<byte>(response));
                return new GatewayTimeSyncResult(wire.ClientSendTicks, wire.ServerNowTicks, wire.ServerTickFrequency);
            }
        }

        /// <summary>
        /// 每个渲染 Update 调用一次，不能放到共享循环的每个固定步中。
        /// 等待或暂停仍采样一次并记入原账本；仅成功封存后提交上行。
        /// </summary>
        internal void TickNetworkBattleCastUpdate()
        {
            var binding = _localBinding;
            var session = HostedBattleCast;
            if (binding?.Clock == null || session == null || !_operation.IsCurrent(binding.Scope.Generation)) return;
            if (binding.RoundTripSource != null)
            {
                var sample = binding.RoundTripSource.Estimate;
                if (sample.HasClockSync)
                    ObserveNetworkPredictionRoundTrip(sample.Samples, sample.RttSecondsEwma,
                        sample.SampleReceivedSeconds, sample.SampleStartedSeconds);
            }
            var decision = binding.Clock.Evaluate(_timingClock.NowSeconds, session.ClockTick);
            if (!decision.Available || binding.NetworkInputFailure != null) session.Suspend();
            if (!IsCurrent() || !session.HasBaseline || _operation.ConnectionRecoveryPending ||
                _replication.PendingStateImport || _context?.CanSubmitGameplayInput != true || session.ClockTick == int.MaxValue ||
                binding.NetworkInputFailure != null) return;
            var tick = session.ClockTick + 1;
            try
            {
                /* 预留整批容量后才消费手势；背压仍允许空 Tick，终结后自动恢复采样。 */
                var commands = session.RemainingInputCapacity >= LocalStateSyncTickInputs.Limit
                    ? binding.ReadNetworkInput(tick, session.LastInputSequence)
                    : Array.Empty<LocalStateSyncTickCommand>();
                if (!IsCurrent() || session.ClockTick != tick - 1) return;
                var scope = session.Scope;
                if (!LocalStateSyncTickInputs.TrySeal(in scope, tick, commands, session.LastInputSequence,
                        session.MovementEnabled, out var batch))
                    throw new InvalidOperationException("状态同步宿主输入批次未通过封存预检。");
                var advance = decision.Available && decision.Steps > 0;
                var hadPrediction = session.HasPrediction;
                if (advance ? !session.AdvanceBatch(in scope, tick, batch) :
                    batch.Count > 0 && !session.RecordAuthorityInputs(in scope, tick, batch))
                    throw new InvalidOperationException("状态同步输入超过原账本容量或生命周期已改变。");
                if (!IsCurrent()) return;
                if (batch.Count > 0)
                    binding.LastNetworkInput = (tick, session.LastInputSequence, batch.Count, !advance,
                        hadPrediction, batch.HasBarrier, decision);
                if (batch.Count > 0) binding.SendNetworkInput(batch);
                if (!IsCurrent()) return;
                for (var step = 1; advance && step < decision.Steps; step++)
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

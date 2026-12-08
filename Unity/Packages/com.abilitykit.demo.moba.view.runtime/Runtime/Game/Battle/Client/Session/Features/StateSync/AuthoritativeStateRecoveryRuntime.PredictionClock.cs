using System;
using System.Collections.Generic;
using AbilityKit.Core.Logging;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;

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
        /// 每个渲染 Update 调用一次，不能放到共享循环的每个固定步中。
        /// 等待或暂停仍采样一次并记入原账本；仅成功封存后提交上行。
        /// </summary>
        internal void TickNetworkBattleCastUpdate()
        {
            var binding = _localBinding;
            var session = HostedBattleCast;
            if (binding?.Clock == null || session == null || !_operation.IsCurrent(binding.Scope.Generation)) return;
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
                if (advance ? !session.AdvanceBatch(in scope, tick, batch) :
                    batch.Count > 0 && !session.RecordAuthorityInputs(in scope, tick, batch))
                    throw new InvalidOperationException("状态同步输入超过原账本容量或生命周期已改变。");
                if (!IsCurrent()) return;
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

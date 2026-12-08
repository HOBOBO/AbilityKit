using System;
using System.Diagnostics;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Runtime.Conditioning;

namespace AbilityKit.Game.Battle
{
    /// <summary>
    /// 用本战斗的提交应答估计新输入到达时的服务端帧，仅用于选择提交目标帧。
    /// </summary>
    internal sealed class MobaFrameInputTiming
    {
        internal const int MaxExtraLeadFrames = 6;
        private const int ArrivalSafetyFrames = 2;
        private const int MaxProjectedFrames = 60;
        private readonly object _gate = new object();
        private NetworkSubmitInputAttempt _anchor;
        private long _conditionSince;
        private long _inboundConditionSince;
        private int _liveSettledFrame;
        private long _liveSettledArrival;
        private int _outboundMs;
        private int _outboundJitterMs;
        private int _inboundMs;
        private int _inboundJitterMs;
        private FrameInputAttemptSnapshot? _first;
        private FrameInputAttemptSnapshot? _retry;
        private int _firstLateCount;
        private int _retryCount;
        private int _retryAcceptedCount;

        internal int ResolveTarget(int baseline, int observedFrame, int lastSettledFrame, int tickRate, long now,
            NetworkConditionProfile outbound, NetworkConditionProfile inbound)
        {
            if (tickRate <= 0) return baseline;
            lock (_gate)
            {
                if (_outboundMs != outbound.BaseLatencyMs || _outboundJitterMs != outbound.JitterMs ||
                    _inboundMs != inbound.BaseLatencyMs || _inboundJitterMs != inbound.JitterMs)
                {
                    if (_inboundMs != inbound.BaseLatencyMs || _inboundJitterMs != inbound.JitterMs)
                        _inboundConditionSince = now;
                    _outboundMs = outbound.BaseLatencyMs;
                    _outboundJitterMs = outbound.JitterMs;
                    _inboundMs = inbound.BaseLatencyMs;
                    _inboundJitterMs = inbound.JitterMs;
                    _conditionSince = now;
                    _anchor = default;
                }

                var upstream = ToFrames(((double)_outboundMs + _outboundJitterMs) / 1000d, tickRate);
                var inboundSeconds = _inboundMs / 1000d;
                long authority = lastSettledFrame;
                var calibrated = false;
                if (_liveSettledArrival > 0 && _liveSettledFrame == lastSettledFrame &&
                    IsRecent(_liveSettledArrival, now))
                {
                    var age = (now - _liveSettledArrival) / (double)Stopwatch.Frequency;
                    var deliveredInbound = _liveSettledArrival >= _inboundConditionSince ? inboundSeconds : 0d;
                    authority = (long)_liveSettledFrame + 1 + ProjectFrames(age + deliveredInbound, tickRate);
                    calibrated = true;
                }

                if (_anchor.SentTimestamp > 0 && now >= _anchor.ReceivedTimestamp &&
                    IsRecent(_anchor.SentTimestamp, now))
                {
                    var arrived = HasReadyTimestamp(_anchor)
                        ? _anchor.ResponseReadyTimestamp : _anchor.ReceivedTimestamp;
                    var age = (now - arrived) / (double)Stopwatch.Frequency;
                    authority = Math.Max(authority, (long)_anchor.Response.ServerFrame +
                        ProjectFrames(age + inboundSeconds, tickRate));
                    calibrated = true;
                }
                else if (!calibrated && upstream > 0)
                {
                    authority = lastSettledFrame > 0
                        ? lastSettledFrame + ToFrames(inboundSeconds, tickRate)
                        : observedFrame;
                }

                if (!calibrated && upstream == 0) return baseline;
                var target = Math.Max(baseline, authority + upstream + ArrivalSafetyFrames);
                var ceiling = (long)baseline + MaxExtraLeadFrames;
                if (calibrated)
                    ceiling = Math.Max(ceiling, authority + MaxExtraLeadFrames);
                return (int)Math.Min(int.MaxValue, Math.Min(target, ceiling));
            }
        }

        internal void ObserveLiveSettlement(int frame, long arrival)
        {
            lock (_gate)
            {
                if (frame <= _liveSettledFrame || arrival <= 0) return;
                _liveSettledFrame = frame;
                _liveSettledArrival = arrival;
            }
        }

        internal void Observe(int target, NetworkSubmitInputAttempt attempt)
        {
            var response = attempt.Response;
            var tooLate = !response.Accepted && response.ReasonCode == MobaFrameInputSubmitStatus.FrameAlreadyProcessed;
            var hasServerFrame = response.Accepted || tooLate ||
                response.ReasonCode == MobaFrameInputSubmitStatus.FrameTooFarAhead ||
                response.ReasonCode == MobaFrameInputSubmitStatus.SupersededMovement;
            var snapshot = new FrameInputAttemptSnapshot(target, hasServerFrame ? (int?)response.ServerFrame : null,
                response.Accepted, response.ReasonCode, HasReadyTimestamp(attempt)
                    ? (attempt.ReceivedTimestamp - attempt.ResponseReadyTimestamp) * 1000d / Stopwatch.Frequency
                    : (double?)null);
            lock (_gate)
            {
                if (attempt.Index == 0)
                {
                    _first = snapshot;
                    if (tooLate) _firstLateCount++;
                }
                else
                {
                    _retry = snapshot;
                    _retryCount++;
                    if (response.Accepted) _retryAcceptedCount++;
                }

                if (hasServerFrame && attempt.SentTimestamp >= _conditionSince &&
                    attempt.SentTimestamp > _anchor.SentTimestamp && attempt.ReceivedTimestamp >= attempt.SentTimestamp)
                    _anchor = attempt;
            }
        }

        internal void ResetAnchor()
        {
            lock (_gate)
            {
                _conditionSince = Stopwatch.GetTimestamp();
                _anchor = default;
                _liveSettledFrame = 0;
                _liveSettledArrival = 0;
            }
        }

        internal (FrameInputAttemptSnapshot? First, FrameInputAttemptSnapshot? Retry, int FirstLate, int Retries, int RetryAccepted) GetDiagnostics()
        {
            lock (_gate) return (_first, _retry, _firstLateCount, _retryCount, _retryAcceptedCount);
        }

        private static long ToFrames(double seconds, int tickRate) => (long)Math.Ceiling(seconds * tickRate);

        private static long ProjectFrames(double seconds, int tickRate) =>
            (long)Math.Min(MaxProjectedFrames, Math.Floor(Math.Max(0d, seconds) * tickRate));

        private static bool IsRecent(long sample, long now) => now >= sample && now - sample <= 2L * Stopwatch.Frequency;

        private static bool HasReadyTimestamp(in NetworkSubmitInputAttempt attempt) => attempt.ResponseReadyTimestamp > 0 &&
            attempt.ResponseReadyTimestamp >= attempt.SentTimestamp && attempt.ResponseReadyTimestamp <= attempt.ReceivedTimestamp;
    }

    internal static class MobaFrameInputSubmitStatus
    {
        internal const int FrameAlreadyProcessed = 3;
        internal const int FrameTooFarAhead = 4;
        internal const int SupersededMovement = 103;
    }

    internal readonly struct FrameInputAttemptSnapshot
    {
        public readonly int TargetFrame;
        public readonly int? ServerFrame;
        public readonly bool Accepted;
        public readonly int Reason;
        public readonly double? ResponseContinuationMs;
        public long? LateFrames => ServerFrame.HasValue ? Math.Max(0L, (long)ServerFrame.Value - TargetFrame) : (long?)null;

        internal FrameInputAttemptSnapshot(int targetFrame, int? serverFrame, bool accepted, int reason, double? responseContinuationMs)
        {
            TargetFrame = targetFrame;
            ServerFrame = serverFrame;
            Accepted = accepted;
            Reason = reason;
            ResponseContinuationMs = responseContinuationMs;
        }
    }
}

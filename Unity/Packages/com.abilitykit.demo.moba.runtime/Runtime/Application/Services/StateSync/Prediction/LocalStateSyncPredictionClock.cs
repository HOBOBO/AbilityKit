using System;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// MOBA 状态同步宿主内部的预测预算。只接收本地单调秒数和已提交帧；
    /// 不拥有世界时钟、输入账本或 FrameSync 的 ideal-frame 状态。
    /// </summary>
    internal sealed class LocalStateSyncPredictionClock
    {
        /// <summary>
        /// 当前预测预算不可用的原因，不代表权威快照或输入代际失效。
        /// </summary>
        internal enum PauseReason { None, AwaitingSnapshot, AwaitingRoundTrip, InvalidTime, SnapshotSilent, RoundTripExpired, LeadLimit }

        /// <summary>
        /// 显式固定步、领先量、静默和时间样本新鲜度预算。
        /// </summary>
        internal readonly struct Options
        {
            internal readonly double FixedDelta, SafetySeconds, SnapshotSilenceSeconds, SampleFreshnessSeconds;
            internal readonly int MaxLeadTicks;

            internal Options(double fixedDelta, double safetySeconds, double sampleIntervalSeconds,
                int maxLeadTicks = 24, double snapshotSilenceSeconds = .5)
            {
                if (!Finite(fixedDelta) || fixedDelta <= 0 || !Finite(safetySeconds) || safetySeconds < 0 ||
                    !Finite(sampleIntervalSeconds) || sampleIntervalSeconds <= 0 || sampleIntervalSeconds > double.MaxValue / 3 ||
                    maxLeadTicks < 1 || maxLeadTicks > 24 || !Finite(snapshotSilenceSeconds) || snapshotSilenceSeconds <= 0)
                    throw new ArgumentOutOfRangeException(nameof(fixedDelta), "状态同步预测时钟需要显式且有界的预算。");
                FixedDelta = fixedDelta;
                SafetySeconds = safetySeconds;
                SampleFreshnessSeconds = sampleIntervalSeconds * 3;
                MaxLeadTicks = maxLeadTicks;
                SnapshotSilenceSeconds = snapshotSilenceSeconds;
            }
        }

        /// <summary>
        /// 单次宿主更新的纯值结果，消费方负责只推进一次预算。
        /// </summary>
        internal readonly struct Decision
        {
            internal readonly PauseReason Reason;
            internal readonly int TargetTick, Steps;
            internal bool Available => Reason == PauseReason.None;
            internal Decision(PauseReason reason, int target = 0, int steps = 0)
            { Reason = reason; TargetTick = target; Steps = steps; }
        }

        private readonly LocalStateSyncCastScope _scope;
        private readonly Options _options;
        /* 仅纯值观测；C 始终由 CastSession 持有。 */
        private long _revision, _sample;
        private int _completed;
        private double _received, _sampled, _rtt, _lastNow;
        private bool _hasNow, _hasSnapshot, _hasRoundTrip;
        internal Decision LastDecision { get; private set; }

        internal LocalStateSyncPredictionClock(in LocalStateSyncCastScope scope, in Options options)
        {
            if (!Finite(options.FixedDelta) || options.FixedDelta <= 0)
                throw new ArgumentException("时钟选项必须显式构造。", nameof(options));
            _scope = scope;
            _options = options;
            LastDecision = new Decision(PauseReason.AwaitingSnapshot);
        }

        internal bool ObserveSnapshot(in LocalStateSyncCastScope scope, long revision, int completedTick, double receivedSeconds)
        {
            if (!_scope.Matches(in scope) || revision <= _revision || completedTick < 0 ||
                _hasSnapshot && (completedTick < _completed || receivedSeconds < _received)) return false;
            _revision = revision;
            if (!Finite(receivedSeconds) || receivedSeconds < 0)
            {
                _hasSnapshot = false;
                return false;
            }
            _hasSnapshot = true;
            _completed = completedTick;
            _received = receivedSeconds;
            return true;
        }

        internal bool ObserveRoundTrip(in LocalStateSyncCastScope scope, long sample, double rttSeconds, double sampledSeconds)
        {
            if (!_scope.Matches(in scope) || sample <= _sample || !Finite(rttSeconds) || rttSeconds < 0 ||
                !Finite(sampledSeconds) || sampledSeconds < 0 || _hasRoundTrip && sampledSeconds < _sampled) return false;
            _hasRoundTrip = true;
            _sample = sample;
            _rtt = rttSeconds;
            _sampled = sampledSeconds;
            return true;
        }

        /// <summary>
        /// 每个宿主 Update 只消费一次 Steps，所有固定步共享最多五步。
        /// 接收年龄加整段 RTT 是下行与上行的总预算估计，不是服务器当前帧。
        /// </summary>
        internal Decision Evaluate(double nowSeconds, int candidateTick)
        {
            PauseReason reason;
            if (!Finite(nowSeconds) || nowSeconds < 0 || _hasNow && nowSeconds < _lastNow)
            {
                _hasNow = false;
                _hasSnapshot = _hasRoundTrip = false;
                return LastDecision = new Decision(PauseReason.InvalidTime);
            }
            _lastNow = nowSeconds;
            _hasNow = true;
            if (!_hasSnapshot) reason = PauseReason.AwaitingSnapshot;
            else if (nowSeconds < _received || _hasRoundTrip && nowSeconds < _sampled) reason = PauseReason.InvalidTime;
            else if (nowSeconds - _received > _options.SnapshotSilenceSeconds) reason = PauseReason.SnapshotSilent;
            else if (!_hasRoundTrip) reason = PauseReason.AwaitingRoundTrip;
            else if (nowSeconds - _sampled > _options.SampleFreshnessSeconds) reason = PauseReason.RoundTripExpired;
            else
            {
                var lead = Math.Floor((nowSeconds - _received + _rtt + _options.SafetySeconds) / _options.FixedDelta);
                if (!Finite(lead) || lead > _options.MaxLeadTicks || (long)candidateTick - _completed > _options.MaxLeadTicks ||
                    lead > int.MaxValue - _completed) reason = PauseReason.LeadLimit;
                else
                {
                    var target = _completed + (int)lead;
                    return LastDecision = new Decision(PauseReason.None, target,
                        (int)Math.Min(5L, Math.Max(0L, (long)target - candidateTick)));
                }
            }
            return LastDecision = new Decision(reason);
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}

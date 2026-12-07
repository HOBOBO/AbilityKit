using System;
using AbilityKit.Deterministic;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal readonly struct MobaAnimationDuration
    {
        internal const int ReferenceTickRate = 30;
        internal const string MinimumDurationField = "minimumActiveDurationRaw";

        internal decimal Milliseconds { get; }
        internal long LogicFrames { get; }
        internal long RawSeconds { get; }
        internal string Summary => $"{Milliseconds:F2} ms · {ReferenceTickRate} Hz 参考逻辑帧 {LogicFrames}";

        private MobaAnimationDuration(decimal milliseconds, long logicFrames, long rawSeconds)
        {
            Milliseconds = milliseconds;
            LogicFrames = logicFrames;
            RawSeconds = rawSeconds;
        }

        internal static bool TryCalculate(JObject action, out MobaAnimationDuration duration)
        {
            duration = default;
            var frames = action?["FrameCount"];
            var rate = action?["FrameRate"];
            if (frames?.Type != JTokenType.Integer || !(rate?.Type is JTokenType.Integer or JTokenType.Float))
                return false;
            try { return TryCalculate(frames.Value<int>(), rate.Value<double>(), out duration); }
            catch (OverflowException) { return false; }
        }

        internal static bool TryCalculate(int frameCount, double frameRate, out MobaAnimationDuration duration)
        {
            duration = default;
            if (frameCount <= 0 || !(frameRate > 0) || double.IsInfinity(frameRate)) return false;
            try
            {
                var rate = (decimal)frameRate;
                if (rate <= 0) return false;
                var seconds = frameCount / rate;
                var raw = decimal.Round(seconds * Fixed64.OneRaw, 0, MidpointRounding.AwayFromZero);
                if (raw <= 0 || raw > long.MaxValue) return false;
                var logicFrames = (long)decimal.Ceiling((decimal)frameCount * ReferenceTickRate / rate);
                duration = new MobaAnimationDuration(seconds * 1000, logicFrames, (long)raw);
                return true;
            }
            catch (OverflowException) { return false; }
        }

        internal static decimal ToMilliseconds(long rawSeconds) => rawSeconds * 1000m / Fixed64.OneRaw;

        internal static bool CanApplyTo(JObject transition)
        {
            if (transition == null || string.IsNullOrWhiteSpace(transition.Value<string>("fromStateId")) ||
                string.IsNullOrWhiteSpace(transition.Value<string>("toStateId")) ||
                transition.Value<bool>("fromAnyState") || transition.Value<bool>("forceImmediate") ||
                transition.Value<bool>("exitMachine")) return false;

            return !(transition.Value<string>("conditionKey") is "controlled" or "dead" or "alive") &&
                   !(transition.Value<string>("toStateId") is "controlled" or "dead");
        }

        internal bool TryApplyTo(JObject transition)
        {
            if (RawSeconds <= 0 || !CanApplyTo(transition) || transition.Value<long>(MinimumDurationField) == RawSeconds)
                return false;
            transition[MinimumDurationField] = RawSeconds;
            return true;
        }
    }
}

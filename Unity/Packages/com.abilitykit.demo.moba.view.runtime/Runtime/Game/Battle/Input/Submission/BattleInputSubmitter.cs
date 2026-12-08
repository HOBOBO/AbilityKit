using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Game.Flow
{
    internal readonly struct BattleInputSubmitter
    {
        private readonly IBattleInputSubmissionPort _input;
        private readonly PlayerId _playerId;
        private readonly WorldId _worldId;

        public BattleInputSubmitter(
            IBattleInputSubmissionPort input,
            PlayerId playerId,
            WorldId worldId)
        {
            _input = input;
            _playerId = playerId;
            _worldId = worldId;
        }

        public bool Submit(in PlayerInputCommand command)
        {
            return _input != null && _input.Submit(in command, _playerId, _worldId);
        }

        /// <summary>
        /// 按会话、预测和最新结算进度选择输入帧，HUD、GM 与实时预览共用同一时钟规则。
        /// </summary>
        internal static int ResolveFrame(BattleContext context)
        {
            var plan = context.Plan;
            var confirmedFrame = context.LastFrame;
            var predictedFrame = context.LastFrame;
            var worldId = BattleInputSessionIdentity.ResolveWorldId(in plan);
            if (context.PredictionStats != null &&
                context.PredictionStats.TryGetFrames(worldId, out var confirmed, out var predicted))
            {
                confirmedFrame = confirmed.Value;
                predictedFrame = predicted.Value;
            }
            var observedFrame = SessionSimRuntimeTuning.ResolveInputObservedFrame(
                context.LastFrame, confirmedFrame, predictedFrame, in plan,
                context.SettledFrames?.Receiver?.MaxReceivedFrame ?? 0);
            var baseline = SessionSimRuntimeTuning.ResolveInputSubmitFrame(observedFrame, in plan);
            return plan.UsesSettledFrames && context.SettledFrames is { } settled
                ? settled.ResolveInputTargetFrame(baseline, observedFrame, context.NetworkCondition)
                : baseline;
        }
    }
}

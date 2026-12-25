using System;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World.Abstractions;

using HostWorldStateSnapshotProvider = AbilityKit.Ability.Host.IWorldStateSnapshotProvider;

namespace AbilityKit.Game.Flow
{
    internal sealed class SessionWorldCatchUpController
    {
        private const int MaxSnapshotsPerStep = 16;
        private const int MaxSettledReplayStepsPerUpdate = 30;

        internal static int DriveSettled(HostRuntime runtime, IWorld world, HostWorldStateSnapshotProvider provider,
            IClientPredictionDriverStats stats, int lastFrame, int authorityTargetFrame, bool canPredict,
            float fixedDelta, int stepsBudget, Action<FramePacket> feed, Action<int> onCommittedFrame = null,
            Action<int, int, bool> observeStep = null)
        {
            if (stepsBudget <= 0) return lastFrame;

            IWorldFrameGuard frameGuard = null;
            world.Services?.TryResolve(out frameGuard);
            var forwardStepsLeft = stepsBudget;
            var recoveryStepsLeft = MaxSettledReplayStepsPerUpdate;
            while (true)
            {
                if (!stats.TryGetFrames(world.Id, out var confirmed, out var predicted)) break;
                lastFrame = predicted.Value;
                var replayPending = stats.IsReplaying && predicted.Value < stats.ReplayToFrame.Value;
                if (confirmed.Value >= authorityTargetFrame && !replayPending && !canPredict) break;
                if (frameGuard != null && !frameGuard.CanAdvance) break;

                /*
                 * 结算已预测的帧和重建后缀共用恢复预算。恢复到原预测帧后，
                 * 仍要保留前进步数，否则连续结算会反复追到同一帧，逐渐耗尽预测领先量。
                 */
                if ((replayPending || (confirmed.Value < authorityTargetFrame && confirmed.Value < predicted.Value)) &&
                    recoveryStepsLeft > 0)
                {
                    recoveryStepsLeft--;
                }
                else
                {
                    if (forwardStepsLeft == 0) break;
                    forwardStepsLeft--;
                }

                runtime.Tick(fixedDelta);
                if (frameGuard != null && !frameGuard.CanCommit) break;
                if (!stats.TryGetFrames(world.Id, out var nextConfirmed, out var nextPredicted)) break;
                lastFrame = nextPredicted.Value;

                if (observeStep != null && runtime.Features.TryGetFeature<IHostRuntimeTickGate>(out var observationGate))
                    observeStep(nextConfirmed.Value, nextPredicted.Value, observationGate.ShouldRunWorldTick);

                /* 仅确认已预测的输入时没有执行世界步进，不产生新的画面帧。 */
                if (provider != null && feed != null &&
                    runtime.Features.TryGetFeature<IHostRuntimeTickGate>(out var gate) && gate.ShouldRunWorldTick)
                    SnapshotProviderDrain.DrainSnapshots(provider, world.Id, nextPredicted, MaxSnapshotsPerStep, feed);
                if (nextPredicted.Value != predicted.Value || stats.IsReplaying)
                    onCommittedFrame?.Invoke(lastFrame);
                if (nextConfirmed.Value == confirmed.Value && nextPredicted.Value == predicted.Value) break;
            }
            return lastFrame;
        }

        public int CatchUpAndFeedSnapshots(
            HostRuntime runtime,
            IWorld world,
            HostWorldStateSnapshotProvider snapshotProvider,
            int lastTickedFrame,
            int driveTargetFrame,
            float fixedDelta,
            int stepsBudget,
            Action<FramePacket> feed)
        {
            return WorldCatchUpDriver.CatchUpAndFeedSnapshots(
                runtime: runtime,
                world: world,
                lastTickedFrame: lastTickedFrame,
                driveTargetFrame: driveTargetFrame,
                fixedDelta: fixedDelta,
                stepsBudget: stepsBudget,
                provider: snapshotProvider,
                maxSnapshotsPerStep: MaxSnapshotsPerStep,
                feed: feed);
        }
    }
}

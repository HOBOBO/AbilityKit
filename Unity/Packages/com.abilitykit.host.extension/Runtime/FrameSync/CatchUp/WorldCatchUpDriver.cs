#nullable enable annotations
using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 按预算追赶目标帧，并在已提交的步进后转发快照。
    /// </summary>
    public static class WorldCatchUpDriver
    {
        /// <summary>
        /// 以给定秒级步长在目标和步数预算内推进宿主，返回本次推进计入的最后帧号。
        /// 若指定世界有帧守卫，须通过前置和提交检查才计入该步；不验证其他世界或提交权威输入。
        /// 在计入该步前同步转发可选快照，异常向调用方传播，已执行的步进不会撤销。
        /// </summary>
        public static int CatchUpAndFeedSnapshots(
            HostRuntime runtime,
            IWorld world,
            int lastTickedFrame,
            int driveTargetFrame,
            float fixedDelta,
            int stepsBudget,
            AbilityKit.Ability.Host.IWorldStateSnapshotProvider provider,
            int maxSnapshotsPerStep,
            Action<FramePacket> feed)
        {
            if (runtime == null) return lastTickedFrame;
            if (world == null) return lastTickedFrame;
            if (driveTargetFrame <= 0) return lastTickedFrame;
            if (stepsBudget <= 0) return lastTickedFrame;

            if (maxSnapshotsPerStep <= 0) maxSnapshotsPerStep = 0;

            var worldId = world.Id;

            var steps = 0;
            while (steps < stepsBudget && lastTickedFrame < driveTargetFrame)
            {
                IWorldFrameGuard frameGuard = null;
                world.Services?.TryResolve(out frameGuard);
                if (frameGuard != null && !frameGuard.CanAdvance) break;
                var nextFrame = lastTickedFrame + 1;
                var frameIndex = new FrameIndex(nextFrame);

                runtime.Tick(fixedDelta);
                if (frameGuard != null && !frameGuard.CanCommit) break;

                if (provider != null && feed != null && maxSnapshotsPerStep > 0)
                {
                    SnapshotProviderDrain.DrainSnapshots(provider, worldId, frameIndex, maxSnapshotsPerStep, feed);
                }

                lastTickedFrame = nextFrame;
                steps++;
            }

            return lastTickedFrame;
        }
    }
}

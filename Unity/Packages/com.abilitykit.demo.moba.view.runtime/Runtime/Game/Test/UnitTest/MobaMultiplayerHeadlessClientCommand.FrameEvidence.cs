using System;
using System.IO;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Flow;
using Newtonsoft.Json;

namespace AbilityKit.Game.Test.UnitTest
{
    public static partial class MobaMultiplayerHeadlessClientCommand
    {
        private static IWorld _settledEvidenceWorld;
        private static MobaSettledFrameReceiver _settledEvidenceReceiver;

        private static void AttachSettledFrameEvidence(BattleContext context)
        {
            if (_options?.FrameSyncEvidence != true || _options.Host != "127.0.0.1" && _options.Host != "localhost" ||
                !context.Plan.UsesSettledFrames || context.RuntimeWorld is not { } world ||
                context.SettledFrames is not { } settled || settled.Receiver is not { } receiver ||
                ReferenceEquals(world, _settledEvidenceWorld) && ReferenceEquals(receiver, _settledEvidenceReceiver) ||
                BattleSessionFeature.ResolveComparisonSession(context) is not { } session ||
                context.PredictionStats == null || !context.PredictionStats.TryGetFrames(world.Id, out var confirmed, out var predicted)) return;

            var identity = settled.Identity;
            var scope = Guid.NewGuid().ToString("N");
            var path = _options.ResultPath + ".framesync-confirmed." + scope + ".jsonl";
            var header = new
            {
                kind = "scope", schemaVersion = 1, scope, role = _options.Role.ToString(),
                identity.RoomId, identity.WorldId, identity.BattleId, identity.RuntimeGeneration,
                tickRate = context.Plan.World.TickRate,
                build = typeof(MobaActorRegistry).Assembly.ManifestModule.ModuleVersionId,
                attachedConfirmed = confirmed.Value, attachedPredicted = predicted.Value,
                attachedConsumed = receiver.LastConsumedFrame,
                coverage = "CanonicalTransformResourceAndActorVersionOnly",
                reference = "None; confirmed client observation, not independent authority"
            };
            File.WriteAllText(path, JsonConvert.SerializeObject(header) + Environment.NewLine);
            var history = new SettledConfirmedFrameEvidence(confirmed.Value, predicted.Value, row =>
                File.AppendAllText(path, JsonConvert.SerializeObject(row) + Environment.NewLine));
            _settledEvidenceWorld = world;
            _settledEvidenceReceiver = receiver;
            session.SetSettledStepObserver((nextConfirmed, nextPredicted, ticked) =>
            {
                if (!ReferenceEquals(context.RuntimeWorld, world) || !ReferenceEquals(context.SettledFrames?.Receiver, receiver)) return;
                history.Observe(nextConfirmed, nextPredicted, receiver.LastConsumedFrame, ticked,
                    frame => SettledConfirmedFrameEvidence.Capture(world, frame));
            });
        }
    }
}

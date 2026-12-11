#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    internal static partial class MobaBattleScenarioCapture
    {
        internal static (Result Playback, IReadOnlyList<BuffPreviewFrame> Buffs, IReadOnlyList<BuffPreviewStep> Steps)
            CaptureBuff(MobaConfigDatabase configs, int buffId, int sourceHero, int targetHero, int applications)
        {
            if (!configs.TryGetBuff(buffId, out _))
                throw new InvalidOperationException($"已发布配置中没有 Buff #{buffId}。");
            var probe = new BuffPreviewProbe(buffId, Math.Clamp(applications, 1, 12));
            var scenario = new TestScenario
            {
                CaseId = $"buff-preview-{buffId}", Seed = 42, TickRate = BuffPreviewProbe.TickRate, TimeoutMs = 9000,
                Actors = new[]
                {
                    new TestActor { Alias = "source", PlayerId = "player_1", HeroId = sourceHero, TeamId = 1, Position = new TestVector3(-2, 0, 0) },
                    new TestActor { Alias = "target", HeroId = targetHero, TeamId = 2, Position = new TestVector3(2, 0, 0) },
                },
                Timeline = new[] { new TestTimelineStep { Action = "wait", AtMs = probe.RemoveAtMs + 500 } },
            };
            var result = CaptureLocal(scenario, configs, 0, probe);
            return (result, probe.Frames.AsReadOnly(), probe.Steps.AsReadOnly());
        }

        internal readonly struct BuffPreviewFrame
        {
            internal readonly int Instances, Stacks;
            internal readonly float Remaining;

            internal BuffPreviewFrame(int instances, int stacks, float remaining) =>
                (Instances, Stacks, Remaining) = (instances, stacks, remaining);
        }

        internal readonly struct BuffPreviewStep
        {
            internal readonly int Frame, Applications;
            internal readonly bool IsRemoval, Changed;

            internal BuffPreviewStep(int frame, int applications, bool isRemoval, bool changed) =>
                (Frame, Applications, IsRemoval, Changed) = (frame, applications, isRemoval, changed);
        }

        private sealed class BuffPreviewProbe
        {
            internal const int TickRate = 30;
            private const int IntervalFrames = 15;
            private readonly int _buffId, _applications;
            private int _target, _source;
            private MobaActorRegistry _registry;
            private MobaBuffService _buffs;

            internal readonly List<BuffPreviewFrame> Frames = new();
            internal readonly List<BuffPreviewStep> Steps = new();
            internal int RemoveAtMs => (_applications + 1) * IntervalFrames * 1000 / TickRate;

            internal BuffPreviewProbe(int buffId, int applications) => (_buffId, _applications) = (buffId, applications);

            internal void Bind(MobaBuffService buffs, MobaActorRegistry registry, IReadOnlyDictionary<string, int> actors)
            {
                _buffs = buffs;
                _registry = registry;
                _source = actors["source"];
                _target = actors["target"];
            }

            internal void Step(int frame)
            {
                if (frame % IntervalFrames != 0) return;
                var index = frame / IntervalFrames;
                if (index <= _applications)
                {
                    var applied = _buffs.ApplyBuffImmediate(_target, _buffId, _source, durationOverrideMs: 0);
                    Steps.Add(new BuffPreviewStep(frame, index, false, applied));
                }
                else if (index == _applications + 1)
                {
                    var removed = _buffs.RemoveBuffsImmediate(_target, _buffId, _source, removeAll: true,
                        reason: MobaExecutionEndReason.Cancelled);
                    Steps.Add(new BuffPreviewStep(frame, 0, true, removed > 0));
                }
            }

            internal void Observe()
            {
                var instances = 0;
                var stacks = 0;
                var remaining = 0f;
                if (_registry.TryGet(_target, out var actor) && actor.hasBuffs && actor.buffs.Active != null)
                {
                    foreach (var buff in actor.buffs.Active)
                    {
                        if (buff == null || buff.BuffId != _buffId || buff.SourceId != _source) continue;
                        instances++;
                        var time = buff.Continuous?.RemainingSeconds ?? buff.Remaining;
                        if (instances == 1 || buff.StackCount > stacks || buff.StackCount == stacks && time > remaining)
                            (stacks, remaining) = (buff.StackCount, time);
                    }
                }
                Frames.Add(new BuffPreviewFrame(instances, stacks, remaining));
            }
        }
    }
}
#endif

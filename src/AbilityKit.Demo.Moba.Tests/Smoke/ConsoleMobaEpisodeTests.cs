using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AbilityKit.AI.Inference;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Console.AutoTest;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Protocol.Moba;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

public sealed class ConsoleMobaEpisodeTests
{
    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Reset_and_step_drive_real_inputs_without_carrying_over_state()
    {
        using var episode = new ConsoleMobaEpisode(_ => CreateBattle(false), maxSteps: 100);
        Assert.Throws<InvalidOperationException>(() => episode.Step());
        var initial = episode.Reset(101);
        Assert.Equal(0, initial.Frame);
        Assert.False(initial.Done);
        Assert.Null(initial.SkillInputOutcome);
        Assert.All(initial.Player.Skills, skill => Assert.True(skill.CombatGatePassed));
        Assert.All(initial.Player.Skills, skill => Assert.False(skill.CastStartConflict));
        Assert.Throws<ArgumentOutOfRangeException>(() => episode.Step(new(Move: new(float.NaN, 0))));
        Assert.Throws<ArgumentException>(() => episode.Step(new(Skill: new(99, SkillInputPhase.Press))));

        var moving = episode.Step(new(Move: new(1, 0)));
        Assert.Equal(1, moving.Frame);
        for (var frame = 0; frame < 8; frame++) moving = episode.Step();
        Assert.True(moving.Player.Position.X > initial.Player.Position.X);

        var reset = episode.Reset(101);
        Assert.Equal(initial.Seed, reset.Seed);
        Assert.Equal(initial.Frame, reset.Frame);
        Assert.Equal(initial.Player.Position, reset.Player.Position);
        Assert.Equal(initial.Opponent.Hp, reset.Opponent.Hp);
        Assert.Equal(initial.Player.Skills.ToArray(), reset.Player.Skills.ToArray());

        var aim = reset.Opponent.Position;
        var result = episode.Step(new(Move: new(0, 0), Skill: new(1, SkillInputPhase.Press,
            AimPosition: aim, AimDirection: new Vec3(0, 0, 1))));
        Assert.Equal(new ConsoleMobaSkillInputOutcome(1, true, null), result.SkillInputOutcome);
        while (!result.Done) result = episode.Step();
        Assert.Equal(100, result.Frame);
        Assert.True(result.Truncated);
        Assert.False(result.Terminated);
        Assert.True(result.Opponent.Hp < reset.Opponent.Hp);
        Assert.InRange(Assert.Single(result.Player.Skills, skill => skill.Slot == 1).RemainingCooldownMs, 1, 6000);
        Assert.Throws<InvalidOperationException>(() => episode.Step());
        Assert.Equal(102, episode.Reset(102).Seed);
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Cast_start_conflict_tracks_basic_attack_until_the_next_cast_can_start()
    {
        using var episode = new ConsoleMobaEpisode(_ => CreateBattle(false), maxSteps: 60);
        var initial = episode.Reset(101);
        var attackSlot = Assert.Single(initial.Player.Skills, skill => skill.SkillId == 30040101).Slot;
        ConsoleMobaAction Press(int slot) => new(Skill: new(slot, SkillInputPhase.Press, initial.Opponent.ActorId,
            initial.Opponent.Position, new Vec3(0, 0, 1)));
        ConsoleMobaSkillObservation ActiveSkill(ConsoleMobaObservation observation) =>
            Assert.Single(observation.Player.Skills, skill => skill.Slot == 1);

        var attacking = episode.Step(Press(attackSlot));
        Assert.Equal(new ConsoleMobaSkillInputOutcome(attackSlot, true, null), attacking.SkillInputOutcome);
        var blocked = ActiveSkill(attacking);
        Assert.True(blocked.CastStartConflict);
        Assert.True(blocked.CombatGatePassed);
        Assert.Equal(0L, blocked.RemainingCooldownMs);

        var current = episode.Step(Press(1));
        Assert.Equal(new ConsoleMobaSkillInputOutcome(1, false, "skill.start.alreadyRunning"), current.SkillInputOutcome);
        Assert.Equal(attacking.Frame + 1, current.Frame);
        while (ActiveSkill(current).CastStartConflict && !current.Done) current = episode.Step();

        Assert.False(current.Done);
        Assert.False(ActiveSkill(current).CastStartConflict);
        Assert.Equal(new ConsoleMobaSkillInputOutcome(1, true, null), episode.Step(Press(1)).SkillInputOutcome);
        Assert.All(episode.Reset(101).Player.Skills, skill => Assert.False(skill.CastStartConflict));
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Gameplay_rejection_commits_the_frame_without_retrying_the_batch()
    {
        using var episode = new ConsoleMobaEpisode(_ => CreateBattle(false), maxSteps: 10);
        episode.Reset(101);

        var rejected = episode.Step(new(Move: new(1, 0), Skill: new(1, SkillInputPhase.Cancel)));

        Assert.Equal(1, rejected.Frame);
        Assert.False(rejected.Done);
        Assert.Equal(new ConsoleMobaSkillInputOutcome(1, false, "skill.input.noRunningForCancel"), rejected.SkillInputOutcome);
        var next = episode.Step();
        Assert.Equal(2, next.Frame);
        Assert.Null(next.SkillInputOutcome);
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Observed_attack_range_matches_runtime_admission_at_the_lux_boundary()
    {
        using var episode = new ConsoleMobaEpisode(seed =>
        {
            var battle = CreateBattle(false);
            var player = battle.Players[0];
            player.HeroId = player.AttributeTemplateId = 3007;
            player.BasicAttackSkillId = 30070101;
            player.SkillIds = [30070201, 30070301, 30070401, 30070501];
            battle.Players[1].PositionZ = seed == 101 ? 1.94f : 0;
            return battle;
        }, maxSteps: 10);

        var edge = episode.Reset(101);
        var attack = Assert.Single(edge.Player.Skills, skill => skill.Slot == 5);
        Assert.Equal(5.5f, attack.EffectiveCastRange);
        Assert.InRange(edge.Opponent.Position.Z - edge.Player.Position.Z, 5.9f, 6f);

        var rejected = episode.Step(new(Skill: new(5, SkillInputPhase.Press, edge.Opponent.ActorId)));
        Assert.Equal(1, rejected.Frame);
        Assert.Equal(new ConsoleMobaSkillInputOutcome(5, false, "skill.cast.noEligibleTarget"), rejected.SkillInputOutcome);
        Assert.Equal(edge.Player.Mana, rejected.Player.Mana);
        Assert.Equal(edge.Opponent.Hp, rejected.Opponent.Hp);
        Assert.Equal(attack.RemainingCooldownMs, Assert.Single(rejected.Player.Skills, skill => skill.Slot == 5).RemainingCooldownMs);
        var next = episode.Step();
        Assert.Equal(2, next.Frame);
        Assert.Null(next.SkillInputOutcome);

        var invalid = Assert.ThrowsAny<InvalidOperationException>(() => episode.Step(new(Skill: new(5,
            SkillInputPhase.Press, int.MaxValue))));
        Assert.Contains("skill.cast.targetMissing", invalid.Message);
        Assert.Contains("Target not found", invalid.Message);
        Assert.Throws<InvalidOperationException>(() => episode.Step());

        var near = episode.Reset(102);
        Assert.Equal(0, near.Frame);
        var accepted = episode.Step(new(Skill: new(5, SkillInputPhase.Press, near.Opponent.ActorId)));
        Assert.Equal(1, accepted.Frame);
        Assert.Equal(new ConsoleMobaSkillInputOutcome(5, true, null), accepted.SkillInputOutcome);
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Failed_world_requires_reset_and_returns_no_observation_for_that_frame()
    {
        using var episode = new ConsoleMobaEpisode(_ => CreateBattle(false), maxSteps: 10);
        episode.Reset(101);
        var battle = Assert.IsType<ConsoleBattleBootstrapper>(typeof(ConsoleMobaEpisode)
            .GetField("_battle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(episode));
        var frame = battle.Context.LastFrame;
        battle.RuntimeServices!.Resolve<IWorldFrameGuard>().FailFrame(new InvalidOperationException("test frame failure"));

        var failed = Assert.ThrowsAny<InvalidOperationException>(() => episode.Step(new(Move: new(1, 0))));
        Assert.Contains($"cannot advance to frame {frame + 1}", failed.Message);
        Assert.Equal(frame, battle.Context.LastFrame);
        Assert.Throws<InvalidOperationException>(() => episode.Step());
        Assert.Equal(0, episode.Reset(101).Frame);
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Rule_ai_batch_moves_and_deals_damage_and_repeats_same_seed()
    {
        const int steps = 150;
        var samples = ConsoleMobaEpisode.SampleRuleAi(_ => CreateBattle(true), new[] { 101, 202, 101 }, steps).ToArray();
        var episodes = samples.GroupBy(sample => sample.Episode).Select(group => group.ToArray()).ToArray();
        Assert.Equal(3, episodes.Length);
        Assert.Equal(new[] { 101, 202, 101 }, episodes.Select(episode => episode[0].Before.Seed));
        Assert.All(episodes, episode =>
        {
            var initial = episode[0].Before;
            Assert.True(initial.Opponent.HasBrain);
            Assert.False(initial.Player.HasBrain);
            Assert.Equal(0, initial.Frame);
            Assert.Equal(Enumerable.Range(1, episode.Length), episode.Select(sample => sample.After.Frame));
            Assert.True(episode[^1].After.Done);
            Assert.Contains(episode, sample => !sample.After.Opponent.Position.Equals(initial.Opponent.Position));
            Assert.Contains(episode, sample => sample.After.Player.Hp < initial.Player.Hp);
        });
        Assert.Equal(episodes[0].Length, episodes[2].Length);
        foreach (var (first, repeated) in episodes[0].Zip(episodes[2]))
        {
            Assert.Equal(first.After.Player.Hp, repeated.After.Player.Hp);
            Assert.Equal(first.After.Opponent.Position, repeated.After.Opponent.Position);
            Assert.Equal(first.After.Opponent.Skills.ToArray(), repeated.After.Opponent.Skills.ToArray());
        }
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Enemy_movement_inference_does_not_change_the_reset_observation()
    {
        using var fixture = new MovementArtifact("valid");
        using var model = ConsoleMobaEnemyMovementModel.TryLoad(fixture.MetadataPath, fixture.ModelPath, TextWriter.Null);
        Assert.NotNull(model);
        using var baseline = new ConsoleMobaEpisode(CreateFarBattle, maxSteps: 20);
        using var candidate = new ConsoleMobaEpisode(CreateFarBattle, maxSteps: 20) { EnemyMovementModel = model };
        foreach (var seed in new[] { 8101, 8209 })
        {
            var expected = baseline.Reset(seed);
            var actual = candidate.Reset(seed);
            Assert.Equal(0, actual.Frame);
            Assert.Equal(expected.Opponent.Position, actual.Opponent.Position);
            Assert.Equal(expected.Opponent.Hp, actual.Opponent.Hp);
            Assert.Equal(expected.Opponent.Skills, actual.Opponent.Skills);
            candidate.Step();
        }

        static BattleStartConfig CreateFarBattle(int seed)
        {
            var config = CreateBattle(true);
            config.Players[1].PositionX = 4.25f;
            config.Players[1].PositionZ = 6.75f;
            return config;
        }
    }

    [Fact, Trait("Gate", "MobaConsoleSmoke")]
    public void Enemy_movement_teacher_pairs_predecision_state_with_rule_input_without_changing_battle()
    {
        var teacher = new ConsoleMobaEnemyMovementTeacher();
        using var baseline = new ConsoleMobaEpisode(CreateBattleAtDistance, maxSteps: 150);
        using var capture = new ConsoleMobaEpisode(CreateBattleAtDistance, maxSteps: 150) { EnemyMovementTeacher = teacher };
        var initial = baseline.Reset(9101);
        var previous = capture.Reset(9101);
        Assert.Equal(initial.Opponent.Position, previous.Opponent.Position);
        Assert.Null(capture.LastEnemyMovementSample);
        var movingLabels = 0;
        var protectedCasts = 0;
        while (!previous.Done)
        {
            var expected = baseline.Step();
            var actual = capture.Step();
            Assert.Equal(expected.Opponent.Position, actual.Opponent.Position);
            Assert.Equal(expected.Opponent.Skills, actual.Opponent.Skills);
            Assert.Equal(expected.Player.Hp, actual.Player.Hp);
            if (teacher.Status == "castProtected")
            {
                Assert.Null(capture.LastEnemyMovementSample);
                protectedCasts++;
            }
            if (capture.LastEnemyMovementSample is { } sample)
            {
                Assert.Equal(84, sample.Observation.Length);
                var playerOffset = previous.Player.ActorId < previous.Opponent.ActorId ? 0 : 10;
                Assert.Equal((previous.Player.Position.X - previous.Opponent.Position.X) / 64f,
                    sample.Observation[playerOffset], precision: 5);
                Assert.Equal((previous.Player.Position.Z - previous.Opponent.Position.Z) / 64f,
                    sample.Observation[playerOffset + 2], precision: 5);
                if (sample.MoveX != 0 || sample.MoveZ != 0) movingLabels++;
            }
            previous = actual;
        }
        Assert.True(movingLabels > 0);
        Assert.True(protectedCasts > 0);

        static BattleStartConfig CreateBattleAtDistance(int seed)
        {
            var config = CreateBattle(true);
            config.Players[1].PositionZ = 5f;
            return config;
        }
    }

    [Theory, Trait("Gate", "MobaConsoleSmoke")]
    [InlineData("valid")]
    [InlineData("wrong-environment")]
    [InlineData("bad-hash")]
    [InlineData("wrong-shape")]
    [InlineData("out-of-range")]
    [InlineData("non-finite")]
    public void Enemy_movement_model_changes_only_movement_or_falls_back_to_rules(string mode)
    {
        using var fixture = new MovementArtifact(mode);
        using var diagnostics = new StringWriter();
        using var model = ConsoleMobaEnemyMovementModel.TryLoad(fixture.MetadataPath, fixture.ModelPath, diagnostics);
        var loadRejected = mode is "wrong-environment" or "bad-hash" or "wrong-shape";
        Assert.Equal(loadRejected, model == null);

        var baseline = Play(null);
        var candidate = Play(model);
        if (mode == "valid")
        {
            Assert.Contains(baseline.Zip(candidate), pair =>
                MathF.Abs(pair.First.Opponent.Position.X - pair.Second.Opponent.Position.X) > 0.01f);
            Assert.Contains(candidate.Zip(candidate.Skip(1)), transition =>
                transition.First.Opponent.Skills.Zip(transition.Second.Opponent.Skills).Any(skill =>
                    skill.Second.RemainingCooldownMs > skill.First.RemainingCooldownMs));
            Assert.True(candidate[^1].Player.Hp < candidate[0].Player.Hp);
            Assert.Equal(baseline[0].Player.Position, candidate[0].Player.Position);
        }
        else
        {
            Assert.Equal(baseline.Length, candidate.Length);
            foreach (var (expected, actual) in baseline.Zip(candidate))
            {
                Assert.Equal(expected.Opponent.Position, actual.Opponent.Position);
                Assert.Equal(expected.Opponent.Skills, actual.Opponent.Skills);
                Assert.Equal(expected.Player.Hp, actual.Player.Hp);
            }
            Assert.Contains(loadRejected ? "Artifact rejected" : "Invalid movement output", diagnostics.ToString());
        }

        static ConsoleMobaObservation[] Play(ConsoleMobaEnemyMovementModel? selected)
        {
            using var episode = new ConsoleMobaEpisode(_ => CreateBattle(true), maxSteps: 120) { EnemyMovementModel = selected };
            var observations = new List<ConsoleMobaObservation> { episode.Reset(6100) };
            while (!observations[^1].Done) observations.Add(episode.Step());
            return observations.ToArray();
        }
    }

    private sealed class MovementArtifact : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("moba-movement-fixture-");

        public MovementArtifact(string mode)
        {
            var length = mode == "wrong-shape" ? 74 : 84;
            var modelType = BehaviorCloningModelExecutor.SupportedModelType;
            var firstWeights = new float[length];
            if (mode == "non-finite") firstWeights[^1] = float.MaxValue;
            var model = JsonSerializer.SerializeToUtf8Bytes(new
            {
                modelType, observationLength = length, continuousActionLength = 2, discreteActionLength = 1,
                continuousWeights = new[] { firstWeights, new float[length] },
                continuousBias = new[] { mode switch { "out-of-range" => 1.25f, "non-finite" => float.MaxValue, _ => 0.15f }, -0.8f },
                discreteDefaults = new[] { 999 }
            });
            File.WriteAllBytes(ModelPath, model);
            File.WriteAllText(MetadataPath, JsonSerializer.Serialize(new
            {
                modelType, observationLength = length, continuousActionLength = 2, discreteActionLength = 1,
                artifactType = BehaviorCloningModelExecutor.SupportedArtifactType,
                schemaVersion = 1, dataSchemaVersion = 1,
                environment = mode == "wrong-environment" ? "shooter" : "moba",
                modelSha256 = Convert.ToHexString(SHA256.HashData(mode == "bad-hash" ? Array.Empty<byte>() : model))
            }));
        }

        public string ModelPath => Path.Combine(_directory.FullName, "model.json");
        public string MetadataPath => Path.Combine(_directory.FullName, "metadata.json");

        public void Dispose()
        {
            File.Delete(ModelPath);
            File.Delete(MetadataPath);
            _directory.Delete();
        }
    }

    private static BattleStartConfig CreateBattle(bool enableOpponentBrain) => new()
    {
        PlayerId = "p1",
        Players = new List<PlayerConfig>
        {
            new()
            {
                PlayerId = "p1", TeamId = 1, HeroId = 3004, AttributeTemplateId = 3004, Level = 1,
                MainType = 1, UnitSubType = 1, PositionX = 7, PositionZ = -4, BasicAttackSkillId = 30040101,
                SkillIds = new List<int> { 30040201, 30040301, 30040401, 30040501 }
            },
            new()
            {
                PlayerId = "p2", TeamId = 2, HeroId = 3005, AttributeTemplateId = 3005, Level = 1,
                MainType = 1, UnitSubType = 1, PositionX = 7, PositionZ = enableOpponentBrain ? 2 : 1,
                BrainId = 100, EnableBrainOnSpawn = enableOpponentBrain, BasicAttackSkillId = 30050101,
                SkillIds = new List<int> { 30050201, 30050301, 30050401, 30050501 }
            }
        }
    };
}

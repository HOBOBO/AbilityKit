using System;
using AbilityKit.Ability.Template;

namespace AbilityKit.Samples.Template
{
    /// <summary>
    /// 用模板公共接口装配并推进一场小队对守卫的 PvE 战斗。
    /// </summary>
    internal static class SquadEncounterQuickstart
    {
        private const int Scout = 1, Medic = 2, Sentinel = 3;
        private const int Strike = 10, Aid = 11, Counter = 12;

        internal static void Run(Action<string> writeLine, int sentinelArmor = 3)
        {
            var definition = new BattleWorldDefinition(ticksPerSecond: 10, directHitSkills: new[]
            {
                new DirectHitSkill(Strike, range: 4, cooldownTicks: 2, damage: 15, resourceCost: 1),
                new DirectHitSkill(Counter, range: 4, cooldownTicks: 0, damage: 11)
            }, directHealSkills: new[]
            {
                new DirectHealSkill(Aid, range: 4, cooldownTicks: 0, healing: 6, resourceCost: 1)
            }, actorDefinitions: new[]
            {
                new BattleActorDefinition(Scout, 0.5f, new BattleActorVitals(20, 20, castResource: 2, armor: 2), new[] { Strike }),
                new BattleActorDefinition(Medic, 0.5f, new BattleActorVitals(16, 16, castResource: 1), new[] { Aid }),
                new BattleActorDefinition(Sentinel, 0.5f, new BattleActorVitals(27, 27, armor: sentinelArmor), new[] { Counter })
            });

            using var world = definition.CreateWorld();
            var lead = world.SpawnActor(Scout, team: 1, position: new BattlePoint(0, 0));
            var wing = world.SpawnActor(Scout, team: 1, position: new BattlePoint(0, 1));
            var medic = world.SpawnActor(Medic, team: 1, position: new BattlePoint(-1, 0));
            var sentinel = world.SpawnActor(Sentinel, team: 2, position: new BattlePoint(2, 0));

            Require(world.TryCastDirectHit(lead, Strike, sentinel), CastResult.Accepted);
            Require(world.TryCastDirectHit(sentinel, Counter, lead), CastResult.Accepted);
            Require(world.TryCastDirectHeal(medic, Aid, lead), CastResult.Accepted);
            StepAndReport(world, writeLine);

            Require(world.TryCastDirectHit(lead, Strike, sentinel), CastResult.CoolingDown);
            Require(world.TryCastDirectHit(wing, Strike, sentinel), CastResult.Accepted);
            StepAndReport(world, writeLine);

            Require(world.TryCastDirectHit(lead, Strike, sentinel), CastResult.Accepted);
            StepAndReport(world, writeLine);

            if (!world.TryGetActor(lead, out var leadState) || !world.TryGetActor(sentinel, out var sentinelState) ||
                !world.TryGetActorCastResource(lead, out var leadResource) || !world.TryGetActorCastResource(wing, out var wingResource))
                throw new InvalidOperationException("Squad encounter state is unavailable.");
            writeLine($"SquadEncounter end leadHp={leadState.Health} sentinelHp={sentinelState.Health} leadResource={leadResource} wingResource={wingResource}");
        }

        private static void Require(CastResult actual, CastResult expected)
        {
            if (actual != expected) throw new InvalidOperationException($"Expected {expected}, received {actual}.");
        }

        private static void StepAndReport(BattleWorld world, Action<string> writeLine)
        {
            world.Step();
            for (var index = 0; index < world.HitCount; index++)
            {
                var hit = world.GetHit(index);
                writeLine($"SquadEncounter tick={world.Tick} hit={hit.SourceId}->{hit.TargetId} damage={hit.Damage} hp={hit.RemainingHealth}");
            }
            for (var index = 0; index < world.HealCount; index++)
            {
                var heal = world.GetHeal(index);
                writeLine($"SquadEncounter tick={world.Tick} heal={heal.SourceId}->{heal.TargetId} amount={heal.Amount} hp={heal.HealthAfter}");
            }
        }
    }
}

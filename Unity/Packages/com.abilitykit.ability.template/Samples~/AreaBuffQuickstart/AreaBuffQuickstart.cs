using System;
using AbilityKit.Ability.Template;

namespace AbilityKit.Samples.Template
{
    /// <summary>
    /// 仅使用模板公共接口验证移动、命中、资源扣费、减防、治疗与击杀清理。
    /// </summary>
    internal static class AreaBuffQuickstart
    {
        internal static void Run(Action<string> writeLine)
        {
            const int areaSkill = 7, projectileSkill = 8, directSkill = 10, healSkill = 11, areaId = 9, buffId = 12;
            var effects = new BattleEffectCatalog(new[]
            {
                new BattleAreaDefinition(areaId, radius: 1, lifetimeTicks: 4, pulseIntervalTicks: 2,
                    buffId: buffId, buffDurationTicks: 3)
            }, pulseEffects: null, buffs: new[] { new BattleBuffDefinition(buffId, armorDelta: -6) });
            var definition = new BattleWorldDefinition(ticksPerSecond: 10, projectileSkills: new[]
            {
                new ProjectileSkill(areaSkill, speed: 80, lifetimeTicks: 5, cooldownTicks: 3, damage: 25,
                    onHitAreaId: areaId, resourceCost: 2),
                new ProjectileSkill(projectileSkill, speed: 80, lifetimeTicks: 5, cooldownTicks: 0, damage: 25,
                    onHitAreaId: 0, resourceCost: 1)
            }, effects: effects, directHitSkills: new[]
            {
                new DirectHitSkill(directSkill, range: 4, cooldownTicks: 0, damage: 25, resourceCost: 1)
            }, directHealSkills: new[]
            {
                new DirectHealSkill(healSkill, range: 4, cooldownTicks: 0, healing: 10, resourceCost: 3)
            });
            using var world = definition.CreateWorld();

            var caster = world.SpawnActor(1, new BattlePoint(0, 0), 0.5f,
                new BattleActorVitals(maxHealth: 100, initialHealth: 100, castResource: 5), new[] { areaSkill, projectileSkill, directSkill });
            var target = world.SpawnActor(2, new BattlePoint(4, 2), 0.5f,
                new BattleActorVitals(maxHealth: 72, initialHealth: 62, castResource: 3, armor: 10, moveSpeed: 20), new[] { healSkill });
            var expectedHealth = 62;

            for (var step = 1; step <= 8; step++)
            {
                var expectedY = step == 2 ? 2f : 0f;
                if (step <= 3 && world.TryMoveActor(target, new BattlePoint(4, expectedY)) != BattleMoveResult.Accepted)
                    throw new InvalidOperationException($"第 {step} 步移动未被接受。");
                if (step == 3 && world.TryCastDirectHit(caster, directSkill, target) != CastResult.TargetOutOfRange)
                    throw new InvalidOperationException("第 3 步前应按已提交位置拒绝超出射程的直击。");
                var skill = step switch { 1 => areaSkill, 4 or 8 => directSkill, 6 => projectileSkill, _ => 0 };
                var cast = skill switch
                {
                    0 => CastResult.Accepted,
                    directSkill => world.TryCastDirectHit(caster, skill, target),
                    _ => world.TryCast(caster, skill, new BattlePoint(1, 0))
                };
                if (cast != CastResult.Accepted)
                    throw new InvalidOperationException($"第 {step} 步示例施法未被接受。");
                if (step == 4 && world.TryCastDirectHeal(target, healSkill, target) != CastResult.Accepted)
                    throw new InvalidOperationException("第 4 步应受理自疗。");
                if (step == 5 && world.TryCastDirectHeal(target, healSkill, target) != CastResult.InsufficientResource)
                    throw new InvalidOperationException("第 5 步应因资源不足拒绝自疗。");
                var expectedCasterResource = step switch { < 4 => 3, < 6 => 2, < 8 => 1, _ => 0 };
                var expectedTargetResource = step < 4 ? 3 : 0;
                if (!world.TryGetActorCastResource(caster, out var casterResource) || casterResource != expectedCasterResource ||
                    !world.TryGetActorCastResource(target, out var targetResource) || targetResource != expectedTargetResource)
                    throw new InvalidOperationException($"第 {step} 步资源未在受理时正确扣除。");
                world.Step();

                var expectedDamage = step switch { 1 or 8 => 15, 4 or 6 => 21, _ => 0 };
                var expectedHealing = step == 4 ? 10 : 0;
                expectedHealth += expectedHealing - expectedDamage;
                var expectedHits = expectedDamage == 0 ? 0 : 1;
                var expectedAreas = step < 5 ? 1 : 0;
                var expectedExpiry = step switch { 3 or 4 => 6, 5 or 6 or 7 => 8, _ => 0 };
                var hasBuff = world.TryGetBuff(target, buffId, caster, out var expiresAtTick);
                var hasArmor = world.TryGetActorArmor(target, out var armor);
                var expectedArmor = expectedHealth == 0 ? 0 : expectedExpiry == 0 ? 10 : 4;
                if (world.Tick != step || world.HitCount != expectedHits || world.HealCount != (step == 4 ? 1 : 0) || world.ProjectileCount != 0 ||
                    world.AreaCount != expectedAreas || hasBuff != (expectedExpiry != 0) || expiresAtTick != expectedExpiry ||
                    hasArmor != (expectedHealth > 0) || armor != expectedArmor ||
                    !world.TryGetActor(target, out var actor) || actor.Health != expectedHealth || actor.Position.X != 4 || actor.Position.Y != expectedY)
                    throw new InvalidOperationException($"第 {step} 步的位置、命中、属性、区域或 Buff 状态不符合预期。");

                if (expectedHits != 0)
                {
                    var hit = world.GetHit(0);
                    if (hit.SourceId != caster || hit.TargetId != target || hit.SkillId != skill ||
                        hit.Damage != expectedDamage || hit.RemainingHealth != actor.Health - expectedHealing)
                        throw new InvalidOperationException($"第 {step} 步的伤害或归因不符合预期。");
                }

                if (expectedHealing != 0)
                {
                    var heal = world.GetHeal(0);
                    if (heal.SourceId != target || heal.TargetId != target || heal.SkillId != healSkill ||
                        heal.Amount != expectedHealing || heal.HealthAfter != actor.Health)
                        throw new InvalidOperationException($"第 {step} 步的治疗或归因不符合预期。");
                }
                if (step == 8 && world.TryGetActorCastResource(target, out _))
                    throw new InvalidOperationException("死亡单位不应保留可查询的资源。");

                writeLine(FormattableString.Invariant(
                    $"AbilityTemplateQuickstart tick={world.Tick} skill={skill} hits={world.HitCount} damage={expectedDamage} heals={world.HealCount} healing={expectedHealing} hp={actor.Health} casterResource={casterResource} targetResource={(step == 8 ? -1 : targetResource)} armor={(hasArmor ? armor : -1)} areas={world.AreaCount} buffExpires={expiresAtTick} targetX={actor.Position.X} targetY={actor.Position.Y}"));
            }
        }
    }
}

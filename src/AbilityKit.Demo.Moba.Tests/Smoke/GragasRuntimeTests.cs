using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Acceptance.LiveSim;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Test.UnitTest;
using AbilityKit.Trace;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Deterministic;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services.Behavior;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Battle.Agent;
using System.Reflection;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

/// <summary>Uses the published hero, flows, triggers and real battle simulation.</summary>
public sealed class GragasRuntimeTests
{
    private const int CurtainCallMode = 32010404;

    [Theory]
    [InlineData("flight")]
    [InlineData("deployed")]
    [InlineData("detonating")]
    public void Q_projectile_and_hfsm_checkpoints_restore_each_phase_without_replaying_gameplay(string phase)
    {
        using var b = new Battle();
        var enemy = b.Spawn("target", 1001, 2, 100, 106);
        b.Cast(1, new Vec3(100, 0, 106));
        b.Until(() => b.Barrels().Count == 1);
        var actor = Assert.Single(b.Barrels());
        if (phase != "flight")
        {
            b.Until(() => b.Areas(42050201).Count == 1);
            b.Setup.TickMilliseconds(700);
        }
        if (phase == "detonating")
        {
            b.Cast(1, Vec3.Zero);
            b.Until(() => b.ProjectilePhase(actor) == "detonating");
            b.Setup.TickMilliseconds(100);
        }
        Assert.Equal(phase, b.ProjectilePhase(actor));
        var hp = b.Setup.GetActorHp(enemy);
        b.RoundtripProjectilePhase(actor);
        Assert.Equal(actor, Assert.Single(b.Barrels()));
        Assert.Equal(phase, b.ProjectilePhase(actor));
        Assert.Equal(hp, b.Setup.GetActorHp(enemy));
        Assert.Equal(phase == "deployed" ? 1 : 0, b.Areas(42050201).Count);
        b.Setup.TickMilliseconds(6000);
        Assert.Empty(b.Barrels());
        Assert.Empty(b.Areas(42050201));
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
        Assert.Equal(1, b.Count(MobaExecutionKind.EffectExecution, 30050211));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Q_keeps_same_actor_at_actual_center_then_plays_half_second_tail(bool manual)
    {
        using var b = new Battle();
        b.Spawn("target", 1001, 2, 100, 106);
        b.Cast(1, new Vec3(100, 0, 106));
        b.Until(() => b.Barrels().Count == 1);
        var original = Assert.Single(b.Barrels());
        b.Until(() => b.Areas(42050201).Count == 1);
        Assert.Equal(original, Assert.Single(b.Barrels()));
        var projectiles = b.Services.Resolve<IProjectileService>();
        var links = b.Services.Resolve<MobaProjectileLinkService>();
        Assert.True(links.TryGetProjectileId(original, out var id));
        Assert.True(projectiles.TryGetRuntimeState(id, out var deployed));
        Assert.True(deployed.HasArrived);
        Assert.InRange(deployed.Position.Z, 105.99f, 106.01f);
        b.Setup.TickMilliseconds(700);
        Assert.Equal("deployed", b.ProjectilePhase(original));
        if (manual) b.Cast(1, new Vec3(110, 0, 110));
        b.Until(() => b.Count(MobaExecutionKind.DamageApply, 30050201) == 1);
        b.Until(() => b.ProjectilePhase(original) == "detonating");
        Assert.Equal(original, Assert.Single(b.Barrels()));
        b.Setup.TickMilliseconds(300);
        Assert.Equal(original, Assert.Single(b.Barrels()));
        b.Setup.TickMilliseconds(300);
        Assert.True(b.Barrels().Count == 0, b.Dump());
        Assert.Empty(b.Areas(42050201));
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
    }
    [Fact]
    public void Q_automatically_explodes_once_with_mature_damage_and_sampled_slow()
    {
        using var b = new Battle();
        var target = b.Spawn("target", 1001, 2, 100, 106);
        b.Set(b.Caster, "MAGIC_ATTACK", 100);
        b.Set(target, "MOVE_SPEED", 100);
        b.Setup.Tick(2);
        var hp = b.Setup.GetActorHp(target);
        b.Cast(1, new Vec3(100, 0, 106));
        b.Until(() => b.Areas(42050201).Count == 1);
        Assert.Equal(hp, b.Setup.GetActorHp(target));
        Assert.Equal(2, b.Param(4));
        b.Setup.TickMilliseconds(4200);
        Assert.InRange(hp - b.Setup.GetActorHp(target), 239.98f, 240.02f);
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
        Assert.InRange(b.Speed(target), 39.98f, 40.02f);
        Assert.Empty(b.Areas(42050201));
        Assert.Equal(0, b.Param(4));
        b.Setup.TickMilliseconds(2200);
        Assert.Equal(100f, b.Speed(target), 3);
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
    }

    [Fact]
    public void Q_manual_recast_is_free_and_keeps_original_cooldown_and_passive_icd()
    {
        using var b = new Battle();
        var target = b.Spawn("target", 1001, 2, 100, 106);
        b.Set(b.Caster, "hp", 300);
        b.Setup.Tick(2);
        b.Cast(1, new Vec3(100, 0, 106));
        b.Until(() => b.Areas(42050201).Count == 1);
        b.Setup.TickMilliseconds(700); // Full Q animation must end before the next input.
        var mana = b.Setup.GetActorMana(b.Caster);
        var hp = b.Setup.GetActorHp(b.Caster);
        Assert.InRange(hp, 335.19f, 335.21f);
        b.Cast(1, new Vec3(100, 0, 108));
        b.Setup.Tick(2);
        Assert.Equal(mana, b.Setup.GetActorMana(b.Caster));
        Assert.Equal(hp, b.Setup.GetActorHp(b.Caster));
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
        Assert.Empty(b.Areas(42050201));
        b.Setup.TickMilliseconds(4500);
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
        Assert.False(b.TryCast(b.Caster, 1, new Vec3(100, 0, 106), 0).Success);
        Assert.True(b.Setup.GetActorHp(target) < b.Setup.GetActorMaxHp(target));
    }

    [Fact]
    public void W_grants_after_drinking_and_consumes_one_source_for_per_target_max_hp_splash()
    {
        using var b = new Battle();
        var target = b.Spawn("target", 1001, 2, 100, 101);
        var splash = b.Spawn("splash", 1001, 2, 101, 101);
        b.Set(b.Caster, "MAGIC_ATTACK", 100);
        b.Set(target, "MAX_HP", 2000);
        b.Set(target, "hp", 2000);
        b.Set(splash, "MAX_HP", 3000);
        b.Set(splash, "hp", 3000);
        b.Setup.Tick(2);
        b.Cast(2, new Vec3(100, 0, 101));
        b.Setup.TickMilliseconds(500);
        Assert.Equal(0, b.Setup.CountActorBuffs(b.Caster, 30050391));
        b.Setup.TickMilliseconds(750);
        Assert.Equal(1, b.Setup.CountActorBuffs(b.Caster, 30050391));
        Assert.Equal(1, b.Param(5));
        b.Cast(5, new Vec3(100, 0, 101), target);
        b.Setup.TickMilliseconds(1900);
        Assert.True(2000 - b.Setup.GetActorHp(target) > 293.98f, b.Dump());
        Assert.InRange(2000 - b.Setup.GetActorHp(target), 293.98f, 294.02f); // 64 physical + 230 magic.
        Assert.InRange(3000 - b.Setup.GetActorHp(splash), 299.98f, 300.02f);
        Assert.Equal(0, b.Setup.CountActorBuffs(b.Caster, 30050391));
        Assert.Equal(0, b.Param(5));
        Assert.Equal(2, b.Count(MobaExecutionKind.DamageApply, 30050701));
    }

    [Theory]
    [InlineData(0f, 90f)]
    [InlineData(100f, 86f)]
    public void W_reduction_reads_defender_ap_at_each_hit_and_expires(float ap, float expected)
    {
        using var b = new Battle();
        var attacker = b.Spawn("attacker", 3005, 2, 100, 101);
        b.Set(attacker, "PHYSICS_ATTACK", 100);
        b.Set(b.Caster, "MAGIC_ATTACK", 0);
        b.Setup.Tick(2);
        b.Cast(2, new Vec3(100, 0, 101));
        b.Setup.Tick(2);
        Assert.Equal(1, b.Setup.CountActorBuffs(b.Caster, 30050381));
        b.Set(b.Caster, "MAGIC_ATTACK", ap); // AP changes after drinking began.
        var hp = b.Setup.GetActorHp(b.Caster);
        Assert.True(b.TryCast(attacker, 5, new Vec3(100, 0, 100), b.Caster).Success);
        b.Setup.TickMilliseconds(500);
        Assert.InRange(hp - b.Setup.GetActorHp(b.Caster), expected - .02f, expected + .02f);
        b.Setup.TickMilliseconds(2300);
        Assert.Equal(0, b.Setup.CountActorBuffs(b.Caster, 30050381));
        hp = b.Setup.GetActorHp(b.Caster);
        Assert.True(b.TryCast(attacker, 5, new Vec3(100, 0, 100), b.Caster).Success);
        b.Setup.TickMilliseconds(500);
        Assert.InRange(hp - b.Setup.GetActorHp(b.Caster), 99.98f, 100.02f);
    }

    [Fact]
    public void E_first_enemy_collision_damages_stuns_and_stops_before_second_target()
    {
        using var b = new Battle();
        var first = b.Spawn("first", 1001, 2, 100, 103);
        var ally = b.Spawn("ally", 1001, 1, 100, 101.5f);
        var second = b.Spawn("second", 1001, 2, 100, 106);
        b.Set(b.Caster, "MAGIC_ATTACK", 100);
        b.Setup.Tick(2);
        var hp = b.Setup.GetActorHp(first);
        b.CastDirection(3, Vec3.Forward);
        var originalCooldownEnd = b.CooldownEnd(3);
        b.Until(() => b.Count(MobaExecutionKind.DamageApply, 30050401) > 0);
        Assert.Equal(5600, originalCooldownEnd - b.CooldownEnd(3));
        Assert.InRange(hp - b.Setup.GetActorHp(first), 139.98f, 140.02f);
        Assert.Equal(1, b.Setup.CountActorBuffs(first, 30050490));
        Assert.Equal(b.Setup.GetActorMaxHp(second), b.Setup.GetActorHp(second));
        Assert.Equal(b.Setup.GetActorMaxHp(ally), b.Setup.GetActorHp(ally));
        Assert.Equal(0, b.Setup.CountActorBuffs(ally, 30050490));
        Assert.InRange(b.Setup.GetActorPosition(b.Caster).Z, 101.8f, 102.6f);
        Assert.True(b.IsStunned(first));
        b.Setup.TickMilliseconds(300);
        Assert.InRange(b.Setup.GetActorPosition(first).Z, 103.8f, 104.1f);
        Assert.True(b.IsStunned(first));
        b.Setup.TickMilliseconds(1400);
        Assert.Equal(0, b.Setup.CountActorBuffs(first, 30050490));
        Assert.False(b.IsStunned(first));
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050401));
    }

    [Theory]
    [InlineData(4, 108f, 107f, 30050501, false)]
    [InlineData(3, 103f, 103f, 30050401, true)]
    public void Gragas_impact_displaces_Jhin_but_both_worlds_enter_curtain_call(int gragasSlot,
        float targetPosition, float aimPosition, int damageId, bool targetIsStunned)
    {
        using var hit = new Battle(targetPosition);
        using var noImpact = new Battle(targetPosition);
        var hitJhin = hit.FindPlayer("jhin");
        var noImpactJhin = noImpact.FindPlayer("jhin");
        var origin = hit.Setup.GetActorPosition(hitJhin);
        var startingTick = hit.Frame.Value;
        hit.Cast(gragasSlot, new Vec3(100, 0, aimPosition));
        hit.Until(() => hit.Count(MobaExecutionKind.DamageApply, damageId) == 1);
        Assert.Equal(targetIsStunned, hit.IsStunned(hitJhin));
        noImpact.Setup.Tick(hit.Frame.Value - startingTick);

        PressCurtainCall(hit, hitJhin);
        PressCurtainCall(noImpact, noImpactJhin);
        for (var tick = 0; tick < 4; tick++)
        {
            hit.Setup.Tick(1);
            noImpact.Setup.Tick(1);
        }

        Assert.True((hit.Setup.GetActorPosition(hitJhin) - origin).Magnitude > 0.1f);
        Assert.Equal(origin, noImpact.Setup.GetActorPosition(noImpactJhin));
        hit.Until(() => hit.Setup.CountActorBuffs(hitJhin, CurtainCallMode) == 1);
        noImpact.Until(() => noImpact.Setup.CountActorBuffs(noImpactJhin, CurtainCallMode) == 1);
    }

    [Fact]
    public void Gragas_impact_from_E_does_not_end_already_committed_curtain_call()
    {
        using var battle = new Battle(103f);
        var jhin = battle.FindPlayer("jhin");
        PressCurtainCall(battle, jhin);
        battle.Until(() => battle.Setup.CountActorBuffs(jhin, CurtainCallMode) == 1);
        battle.Cast(3, new Vec3(100, 0, 103));
        battle.Until(() => battle.Count(MobaExecutionKind.DamageApply, 30050401) == 1);
        Assert.True(battle.IsStunned(jhin));
        Assert.Equal(1, battle.Setup.CountActorBuffs(jhin, CurtainCallMode));
        battle.Setup.Tick(4);
        Assert.Equal(1, battle.Setup.CountActorBuffs(jhin, CurtainCallMode));
    }

    private static void PressCurtainCall(Battle battle, int actorId)
    {
        var input = new SkillInputEvent(4, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 116),
            aimDir: Vec3.Forward, targetFrame: battle.Frame.Value, inputSequence: 1);
        var result = battle.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(actorId, in input);
        Assert.True(result.Success, result.Code);
    }

    [Fact]
    public void Gragas_impact_from_E_denies_Annie_W_without_committing_an_action()
    {
        const int annieWSlot = 2;
        const int annieW = 30030301;
        const int impact = 30050401;
        using var authority = new Battle(103f, annie: true);
        using var prediction = new Battle(103f, annie: true);
        var target = authority.FindPlayer("annie");
        var predictedTarget = prediction.FindPlayer("annie");

        var startingTick = authority.Frame.Value;
        authority.Cast(3, new Vec3(100, 0, 103));
        authority.Until(() => authority.Count(MobaExecutionKind.DamageApply, impact) == 1);
        prediction.Setup.Tick(authority.Frame.Value - startingTick);
        Assert.Equal(authority.Frame, prediction.Frame);
        Assert.True(authority.IsStunned(target));
        Assert.False(prediction.IsStunned(predictedTarget));

        var authorityCast = authority.Services.Resolve<SkillCastCoordinator>();
        var predictionCast = prediction.Services.Resolve<SkillCastCoordinator>();
        Assert.Equal("caster_execution_blocked", authorityCast.CheckCombatRules(target, annieW).Message);
        var press = new SkillInputEvent(annieWSlot, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 100),
            aimDir: new Vec3(0, 0, -1), targetFrame: authority.Frame.Value, inputSequence: 1);
        var denied = authorityCast.TryHandleInputResult(target, in press);
        var accepted = predictionCast.TryHandleInputResult(predictedTarget, in press);
        Assert.False(denied.Success);
        Assert.True(accepted.Success, accepted.Code);
        Assert.False(authorityCast.TryGetRunningBySlot(target, annieWSlot, out _));
        Assert.True(predictionCast.TryGetRunningBySlot(predictedTarget, annieWSlot, out var running));
        Assert.Equal(annieW, running.SkillId);

        Assert.Equal(1, authority.Setup.CountActorBuffs(target, 30050490));
        Assert.Equal(1, authority.Setup.CountActorBuffs(authority.Caster, 30050090));
        var registry = authority.Services.Resolve<MobaActorRegistry>();
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, target, registry.GetEntityVersion(target));
        Assert.Contains("运动截面含有未覆盖的持续对象或角色关系：skill_pipeline:", RejectedCut(revision: 1));

        var impactTick = authority.Frame.Value;
        authority.Until(() => !authorityCast.TryGetRunningBySlot(authority.Caster, 3, out _) && !authority.IsStunned(target));
        prediction.Setup.Tick(authority.Frame.Value - impactTick);
        Assert.False(authorityCast.TryGetRunningBySlot(target, annieWSlot, out _));
        Assert.True(predictionCast.TryGetRunningBySlot(predictedTarget, annieWSlot, out _));
        var settledTick = authority.Frame.Value;
        var settledStamp = new LocalStateSyncCastStamp(in scope, settledTick, 2);
        var rows = registry.CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(registry.TryGet(id, out var actor));
            var position = actor.transform.Value.Position;
            var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, position.X, position.Y, position.Z, 0, 0, 0,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, id == target ? 3003 : 3005, id);
        }).ToArray();
        var cut = LocalStateSyncBattleRosterCut.Capture(authority.Services, in settledStamp, rows);
        var row = Assert.Single(rows, state => state.ActorId == target);
        Assert.True(registry.TryGet(target, out var annie));
        var import = new MobaActorStateImport(target, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax,
            row.TeamId, row.Kind, row.Code, 1);
        var economy = new LocalStateSyncCastEconomy(annie.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
            ReadSlot(1), ReadSlot(annieWSlot));
        using var candidate = new LocalStateSyncBattleCastWorld(in scope, 1f / 30, Battle.CreateColdStateSyncWorld);
        candidate.Restore(new LocalStateSyncBattleCastCut(settledTick, import, economy, roster: cut));
        var candidateServices = Assert.IsType<EntitasWorld>(candidate.ProjectionWorld).Services;
        var candidateCast = candidateServices.Resolve<SkillCastCoordinator>();
        Assert.False(candidateCast.TryGetRunningBySlot(target, annieWSlot, out _));
        Assert.Equal(authority.Setup.GetActorPosition(target), candidate.Read().Position);

        var expectedBuff = Assert.IsType<BuffContinuousRuntime>(ReadTimedBuff(authority.Services));
        var restoredBuff = Assert.IsType<BuffContinuousRuntime>(ReadTimedBuff(candidateServices));
        Assert.NotSame(expectedBuff, restoredBuff);
        Assert.Equal(expectedBuff.SourceContextId, restoredBuff.SourceContextId);
        Assert.Equal(expectedBuff.Runtime.RuntimeContextId, restoredBuff.Runtime.RuntimeContextId);
        Assert.Equal(expectedBuff.Runtime.StackCount, restoredBuff.Runtime.StackCount);
        Assert.Equal(expectedBuff.RemainingRaw, restoredBuff.RemainingRaw);
        var firstExpiredTick = -1;
        for (var offset = 1; offset <= 370; offset++)
        {
            authority.Setup.Tick(1);
            Assert.True(candidate.TryStep(settledTick + offset, null, out var rejection), rejection);
            Assert.Equal(ReadTimedBuff(authority.Services)?.RemainingRaw, ReadTimedBuff(candidateServices)?.RemainingRaw);
            if (ReadTimedBuff(authority.Services) != null) continue;
            firstExpiredTick = authority.Frame.Value;
            break;
        }
        Assert.True(firstExpiredTick > settledTick);
        Assert.Equal(firstExpiredTick, candidate.Read().Tick);
        Assert.Null(ReadTimedBuff(candidateServices));

        LocalStateSyncCastSlot ReadSlot(int number)
        {
            var slot = annie.skillLoadout.ActiveSkills[number - 1];
            return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }

        static BuffContinuousRuntime? ReadTimedBuff(IWorldResolver services) => services.Resolve<MobaContinuousManager>()
            .GetAllContinuous().OfType<BuffContinuousRuntime>().SingleOrDefault(buff => buff.BuffId == 30050090);

        string RejectedCut(int revision)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, authority.Frame.Value, revision);
            return Assert.Throws<InvalidOperationException>(() =>
                LocalStateSyncMotionRosterCut.Capture(authority.Services, in stamp, includeIntervals: true, includeTimedBuffs: true)).Message;
        }
    }

    [Theory]
    [InlineData(4, 108f, 107f, 30050501)]
    [InlineData(3, 103f, 103f, 30050401)]
    public void Gragas_impact_state_sync_cut_refuses_uncovered_Jhin_dependencies_without_mutation(int gragasSlot,
        float targetPosition, float aimPosition, int damageId)
    {
        using var battle = new Battle(targetPosition);
        var jhin = battle.FindPlayer("jhin");
        PressCurtainCall(battle, jhin);
        battle.Until(() => battle.Setup.CountActorBuffs(jhin, CurtainCallMode) == 1);
        battle.Cast(gragasSlot, new Vec3(100, 0, aimPosition));
        battle.Until(() => battle.Count(MobaExecutionKind.DamageApply, damageId) == 1);

        var registry = battle.Services.Resolve<MobaActorRegistry>();
        Assert.Equal(new[] { jhin, battle.Caster }.OrderBy(actor => actor), registry.CopyActorIdsInOrder());
        Assert.True(registry.TryGet(jhin, out var jhinActor));
        var intervals = battle.Services.Resolve<MobaTriggerIntervalContinuousService>();
        var magazine = Assert.Single(intervals.CaptureRollbackEntries(), entry => entry.ProcessId == 30010010);
        Assert.Equal(jhin, magazine.SourceActorId);
        Assert.Contains(jhinActor.passiveSkillTriggerListeners.Active, listener => listener.SourceContextId == magazine.OwnerContextId);
        var pose = jhinActor.transform.Value;
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, jhin, registry.GetEntityVersion(jhin));
        var stamp = new LocalStateSyncCastStamp(in scope, battle.Frame.Value, 1);
        var rows = registry.CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(registry.TryGet(id, out var entity));
            var transform = entity.transform.Value;
            var hp = entity.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, transform.Position.X, transform.Position.Y, transform.Position.Z,
                (float)Math.Atan2(transform.Forward.X, transform.Forward.Z), 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(),
                (int)entity.team.Value, 1, id == jhin ? 3001 : 3005, id == jhin ? 1 : 2);
        }).ToArray();
        var exception = Assert.Throws<InvalidOperationException>(() =>
            LocalStateSyncBattleRosterCut.Capture(battle.Services, in stamp, rows));
        Assert.Contains("skill_pipeline", exception.Message);
        var buffError = Assert.Throws<InvalidOperationException>(() =>
            battle.Services.Resolve<MobaBuffStateRecoveryProvider>().CaptureTimedBuffCut());
        Assert.Contains($"本地计时 Buff {CurtainCallMode} 含有未覆盖的依赖", buffError.Message);
        Assert.Equal(magazine, Assert.Single(intervals.CaptureRollbackEntries(), entry => entry.ProcessId == 30010010));
        Assert.Equal(pose, jhinActor.transform.Value);
        Assert.Equal(1, battle.Count(MobaExecutionKind.DamageApply, damageId));
        Assert.Equal(1, battle.Setup.CountActorBuffs(jhin, CurtainCallMode));
        Assert.Equal(1, battle.Setup.CountActorBuffs(battle.Caster, 30050090));
        if (gragasSlot == 3) Assert.Equal(1, battle.Setup.CountActorBuffs(jhin, 30050490));
    }

    [Fact]
    public void Settled_curtain_call_cut_refuses_uncovered_mode_and_keeps_natural_exit()
    {
        const int phaseParameter = 11, shotSlot = 5, regularShot = 30010501;
        using var battle = new Battle(108f);
        var services = battle.Services;
        var actorId = battle.FindPlayer("jhin");
        var registry = services.Resolve<MobaActorRegistry>();
        Assert.True(registry.TryGet(actorId, out var actor));
        var cast = services.Resolve<SkillCastCoordinator>();
        var cues = services.Resolve<MobaPresentationCueSnapshotService>();
        var hfsms = services.Resolve<MobaCharacterHfsmParameterService>();
        var slots = services.Resolve<MobaSkillSlotCandidateService>();
        var combatRules = services.Resolve<MobaCombatRulesService>();
        var baseSkill = actor.skillLoadout.ActiveSkills[shotSlot - 1].SkillId;
        var initialAction = actor.characterHfsm.Runtime.Action;

        PressCurtainCall(battle, actorId);
        battle.Until(() => battle.Setup.CountActorBuffs(actorId, CurtainCallMode) == 1 &&
            !cast.TryGetLatestRunning(actorId, out _));
        Assert.Empty(cast.CaptureRunnerState(typed: true).Entries);
        var runtime = actor.characterHfsm.Runtime;
        var action = runtime.Action;
        Assert.NotEqual(initialAction.Path, action.Path);
        Assert.False(combatRules.CanMove(actorId));
        Assert.Equal(1f, runtime.ResolveParameter(phaseParameter));
        Assert.True(runtime.TryGetFrozenAim(out var aimPoint, out var aimDirection));
        var source = Assert.Single(services.Resolve<MobaContinuousManager>().GetAllContinuous().OfType<BuffContinuousRuntime>(),
            item => item.BuffId == CurtainCallMode);
        var resolvedSlot = slots.Resolve(actorId, shotSlot, baseSkill, hfsms);
        Assert.Equal(regularShot, resolvedSlot.EffectiveSkillId);
        Assert.Equal(source.ModifierSourceId, resolvedSlot.ProviderSourceId);
        var cue = Assert.Single(cues.ActiveCues.Values, item => item.Entry.SourceContextId == source.SourceContextId);
        Assert.Equal(CurtainCallMode, cue.Entry.SourceConfigId);
        var remaining = source.RemainingRaw;
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, actorId,
            registry.GetEntityVersion(actorId));
        var stamp = new LocalStateSyncCastStamp(in scope, battle.Frame.Value, 1);
        var rows = registry.CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(registry.TryGet(id, out var member));
            var position = member.transform.Value.Position;
            var hp = member.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, position.X, position.Y, position.Z, 0, 0, 0,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)member.team.Value, 1, id == actorId ? 3001 : 3005, id);
        }).ToArray();

        var error = Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.Capture(services, in stamp, rows));
        Assert.Contains($"本地计时 Buff {CurtainCallMode} 含有未覆盖的依赖", error.Message);
        Assert.Equal(remaining, source.RemainingRaw);
        Assert.Equal(action, runtime.Action);
        Assert.False(combatRules.CanMove(actorId));
        Assert.True(runtime.TryGetFrozenAim(out var unchangedPoint, out var unchangedDirection));
        Assert.Equal((aimPoint, aimDirection), (unchangedPoint, unchangedDirection));
        Assert.Equal(resolvedSlot, slots.Resolve(actorId, shotSlot, baseSkill, hfsms));
        Assert.True(cues.TryGetActiveCue(cue.Key, out var unchangedCue));
        Assert.Equal(cue.Entry, unchangedCue.Entry);
        Assert.Equal(0, battle.Count(MobaExecutionKind.BuffRemove, CurtainCallMode));

        for (var step = 0; step < 460 && battle.Setup.CountActorBuffs(actorId, CurtainCallMode) != 0; step++)
            battle.Setup.Tick(1);
        Assert.Equal(0, battle.Setup.CountActorBuffs(actorId, CurtainCallMode));
        for (var step = 0; step < 4; step++)
        {
            Assert.Equal(1, battle.Count(MobaExecutionKind.BuffRemove, CurtainCallMode));
            Assert.False(cues.TryGetActiveCue(cue.Key, out _));
            Assert.NotEqual(regularShot, slots.Resolve(actorId, shotSlot, baseSkill, hfsms).EffectiveSkillId);
            battle.Setup.Tick(1);
        }
        Assert.Equal(initialAction.ModeId, runtime.Action.ModeId);
        Assert.False(runtime.TryGetFrozenAim(out _, out _));
        Assert.True(combatRules.CanMove(actorId));
    }

    [Fact]
    public void Jhin_frame_checkpoint_rebinds_magazine_owner_and_preserves_committed_curtain_call()
    {
        using var battle = new Battle(108f);
        var jhin = battle.FindPlayer("jhin");
        PressCurtainCall(battle, jhin);
        battle.Until(() => battle.Setup.CountActorBuffs(jhin, CurtainCallMode) == 1);
        var coordinator = battle.CreateRollbackCoordinator();
        var frame = battle.Frame;
        var anchor = Read();
        Assert.Equal(1, anchor.ModeCount);
        Assert.True(coordinator.CaptureAndStore(frame));
        var expected = new (long Owner, int Source, long Elapsed, long Next, bool Paused, int ModeCount)[4];
        for (var step = 0; step < expected.Length; step++)
        {
            battle.Setup.Tick(1);
            expected[step] = Read();
        }

        battle.Restore(coordinator, frame);
        Assert.Equal(anchor, Read());
        foreach (var step in expected)
        {
            battle.Setup.Tick(1);
            Assert.Equal(step, Read());
        }

        (long Owner, int Source, long Elapsed, long Next, bool Paused, int ModeCount) Read()
        {
            var actor = battle.Services.Resolve<MobaActorRegistry>();
            Assert.True(actor.TryGet(jhin, out var entity));
            var interval = Assert.Single(battle.Services.Resolve<MobaTriggerIntervalContinuousService>().CaptureRollbackEntries(),
                entry => entry.ProcessId == 30010010);
            Assert.Contains(entity.passiveSkillTriggerListeners.Active, listener => listener.SourceContextId == interval.OwnerContextId);
            return (interval.OwnerContextId, interval.ModifierSourceId, interval.ElapsedRaw, interval.IntervalRemainingRaw,
                interval.Paused, battle.Setup.CountActorBuffs(jhin, CurtainCallMode));
        }
    }

    [Fact]
    public void E_and_R_distinguish_published_suppression_from_same_tick_composition()
    {
        var miss = RunPair(rHits: false, allowOverlap: false);
        var published = RunPair(rHits: true, allowOverlap: false);
        var overlap = RunPair(rHits: true, allowOverlap: true);

        var impact = Array.FindIndex(published, sample => sample.Knockback.HasValue);
        Assert.InRange(impact, 1, published.Length - 3);
        Assert.Equal(impact, Array.FindIndex(overlap, sample => sample.Knockback.HasValue));
        Assert.All(miss, sample => Assert.Null(sample.Knockback));
        Assert.Equal(miss[impact - 1].Position, published[impact - 1].Position);
        Assert.Equal(published[impact - 1].Position, overlap[impact - 1].Position);

        Assert.Equal(miss[impact].Position, published[impact].Position);
        Assert.Equal(published[impact].Position, overlap[impact].Position);
        var frozen = Assert.IsType<MotionSourceSnapshot>(published[impact].Dash);
        var checkedTicks = 0;
        for (var index = impact + 1; index < published.Length; index++)
        {
            var previous = published[index - 1];
            var current = published[index];
            if (previous.Knockback is not { } priorKnockback || current.Knockback is not { } knockback) break;
            if (overlap[index - 1].Dash is not { } priorDash || overlap[index].Dash is not { } dash) break;

            var configured = overlap[index];
            Assert.Equal(MotionGroups.Control, knockback.GroupId);
            Assert.Equal(MotionGroups.Ability, dash.GroupId);
            Assert.Equal(frozen.TimeLeft, Assert.IsType<MotionSourceSnapshot>(current.Dash).TimeLeft);
            Assert.True(dash.TimeLeft < priorDash.TimeLeft);
            Assert.True(knockback.TimeLeft < priorKnockback.TimeLeft);

            var rDelta = knockback.Vector0 * (priorKnockback.TimeLeft - knockback.TimeLeft);
            var eDelta = dash.Vector0 * (priorDash.TimeLeft - dash.TimeLeft);
            Assert.True(rDelta.X > .1f && eDelta.Z > .1f);
            Near(rDelta, current.Output.DesiredDelta);
            Near(rDelta, current.Output.AppliedDelta);
            Near(eDelta, miss[index].Output.DesiredDelta);
            Near(rDelta + eDelta, configured.Output.DesiredDelta);
            Near(configured.Output.DesiredDelta, configured.Output.AppliedDelta);
            Near(configured.Output.AppliedDelta, configured.Position - overlap[index - 1].Position);
            checkedTicks++;
        }

        Assert.True(checkedTicks >= 3, $"Expected several solved overlap ticks, observed {checkedTicks}.");
        Assert.Contains(published.Skip(impact + 1), sample =>
            !sample.Knockback.HasValue && sample.Dash is { } dash && dash.TimeLeft < frozen.TimeLeft &&
            sample.Output.AppliedDelta.Z > .1f);

        static void Near(Vec3 expected, Vec3 actual) =>
            Assert.True((actual - expected).SqrMagnitude < .000001f, $"Expected {expected}, observed {actual}.");

        static (Vec3 Position, MotionOutput Output, MotionSourceSnapshot? Dash, MotionSourceSnapshot? Knockback)[]
            RunPair(bool rHits, bool allowOverlap)
        {
            using var battle = new Battle();
            var opponent = battle.Spawn("opponent", 3005, 2, 98, 96);
            battle.Setup.Tick(2);
            var result = battle.Services.Resolve<SkillCastCoordinator>().TryCastBySlot(opponent, 4,
                new Vec3(98, 0, rHits ? 102 : 90), rHits ? Vec3.Forward : -Vec3.Forward, 0);
            Assert.True(result.Success, result.FailReason);
            var links = battle.Services.Resolve<MobaProjectileLinkService>();
            var projectiles = new List<MobaProjectileLinkDiagnostics>();
            battle.Until(() =>
            {
                projectiles.Clear();
                links.CopyDiagnosticsTo(projectiles);
                return projectiles.Any(link => link.Source.ProjectileConfigId == 32050501);
            });
            battle.Setup.Tick(5);
            battle.CastDirection(3, Vec3.Forward);
            var samples = new (Vec3, MotionOutput, MotionSourceSnapshot?, MotionSourceSnapshot?)[45];
            for (var index = 0; index < samples.Length; index++)
            {
                battle.Setup.Tick(1);
                var motion = battle.ReadCasterMotion();
                if (index == 0 && allowOverlap)
                    motion.Pipeline.Policy.SetSuppressedGroups(MotionGroups.Control, MotionGroups.Locomotion, MotionGroups.Path);
                var sources = motion.Pipeline.CaptureSourceOrder();
                samples[index] = (battle.Transform.Position, motion.Output,
                    Read(sources.OfType<MobaCollisionDashMotionSource>().SingleOrDefault()),
                    Read(sources.OfType<FixedDeltaMotionSource>().SingleOrDefault()));
            }

            Assert.Equal(1, battle.Count(MobaExecutionKind.SkillCast, 30050401));
            Assert.Equal(1, battle.Count(MobaExecutionKind.SkillCast, 30050501));
            var rDamageCount = battle.Count(MobaExecutionKind.DamageApply, 30050501);
            Assert.True(rDamageCount == (rHits ? 1 : 0),
                $"R planned {(rHits ? "hit" : "miss")}, observed {rDamageCount} damage applications.\n{battle.Dump(opponent)}");
            Assert.Equal(0, battle.Count(MobaExecutionKind.DamageApply, 30050401));
            return samples;
        }

        static MotionSourceSnapshot? Read(IMotionSnapshotSource? source) =>
            source != null && source.ExportSnapshot(out var snapshot) && snapshot.IsActive ? snapshot : null;
    }

    [Fact]
    public void E_and_R_rebuild_active_motion_on_an_independent_two_actor_roster()
    {
        using var authority = new Battle();
        using var candidate = new Battle();
        var opponent = authority.Spawn("opponent", 3005, 2, 98, 96);
        Assert.Equal(opponent, candidate.Spawn("opponent", 3005, 2, 98, 96));
        authority.Setup.Tick(2);
        authority.ReadCasterMotion().Pipeline.Policy.SetSuppressedGroups(MotionGroups.Control, MotionGroups.Locomotion, MotionGroups.Path);
        Assert.True(authority.TryCast(opponent, 4, new Vec3(98, 0, 102), 0).Success);
        var links = authority.Services.Resolve<MobaProjectileLinkService>();
        authority.Until(() => links.ActiveCount == 1);
        authority.Setup.Tick(5);
        authority.CastDirection(3, Vec3.Forward);
        authority.Until(() => authority.ReadCasterMotion().Pipeline.CaptureSourceOrder().Any(source =>
            source is FixedDeltaMotionSource && source.IsActive));
        authority.Setup.Tick(1);

        var frame = authority.Frame.Value;
        var registry = authority.Services.Resolve<MobaActorRegistry>();
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, authority.Caster,
            registry.GetEntityVersion(authority.Caster));
        var stamp = new LocalStateSyncCastStamp(in scope, frame, 1);
        var unsupported = Assert.Throws<InvalidOperationException>(() => LocalStateSyncMotionRosterCut.Capture(authority.Services, in stamp));
        Assert.Contains("未覆盖", unsupported.Message);
        /*
         * 聚焦运动恢复，与完整配方分开验收。先证明不能漏掉正式世界的其他持续对象，
         * 再在测试端隔离这些对象，不改变生产配置或正常恢复语义。
         */
        EndUncoveredContinuous(authority);
        authority.Setup.Tick(1);
        frame = authority.Frame.Value;
        stamp = new LocalStateSyncCastStamp(in scope, frame, 1);
        var cut = LocalStateSyncMotionRosterCut.Capture(authority.Services, in stamp);
        var expected = ReadMotion(authority);
        Assert.Equal(2, expected.Length);

        candidate.Setup.Tick(frame - candidate.Frame.Value);
        EndUncoveredContinuous(candidate);
        var candidateRegistry = candidate.Services.Resolve<MobaActorRegistry>();
        foreach (var id in registry.CopyActorIdsInOrder())
        {
            Assert.True(registry.TryGet(id, out var sourceActor));
            Assert.True(candidateRegistry.TryGet(id, out var targetActor));
            targetActor.ReplaceTransform(sourceActor.transform.Value);
        }
        var contexts = authority.Services.Resolve<MobaExecutionContextRegistry>();
        candidate.Services.Resolve<MobaExecutionContextRegistry>().RestoreLocalRegistry(contexts.CaptureLifecycleSnapshot(), contexts.NextContextId);
        var runtimes = authority.Services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
        candidate.Services.Resolve<MobaSkillCastRuntimeService>().RestoreRollbackSnapshot(in runtimes);
        var wrongStamp = new LocalStateSyncCastStamp(in scope, frame, 2);
        Assert.Throws<InvalidOperationException>(() => cut.Restore(candidate.Services, in wrongStamp));
        cut.Restore(candidate.Services, in stamp);
        Assert.Equal(expected, ReadMotion(candidate));
        Assert.NotSame(authority.ReadCasterMotion().Pipeline, candidate.ReadCasterMotion().Pipeline);
        Assert.DoesNotContain(authority.ReadCasterMotion().Pipeline.CaptureSourceOrder(), source =>
            candidate.ReadCasterMotion().Pipeline.ContainsSource(source));
        var authorityDash = Assert.Single(authority.ReadCasterMotion().Pipeline.CaptureSourceOrder().OfType<MobaCollisionDashMotionSource>());
        var candidateDash = Assert.Single(candidate.ReadCasterMotion().Pipeline.CaptureSourceOrder().OfType<MobaCollisionDashMotionSource>());
        Assert.True(authorityDash.Callback.IsValid);
        Assert.Equal(authorityDash.Callback, candidateDash.Callback);
        Assert.Equal(authorityDash.SourceContextId, candidateDash.SourceContextId);
        Assert.False(candidateDash.HitClaimed);

        for (var step = 0; step < 3; step++)
        {
            authority.Setup.Tick(1);
            candidate.Setup.Tick(1);
            Assert.Equal(authority.Transform.Position, candidate.Transform.Position);
            Assert.Equal(authority.ReadCasterMotion().Output.AppliedDelta, candidate.ReadCasterMotion().Output.AppliedDelta);
            Assert.Equal(ReadMotion(authority), ReadMotion(candidate));
        }
        Assert.Equal(0, candidate.Count(MobaExecutionKind.SkillCast, 30050401));
        Assert.Equal(0, candidate.Count(MobaExecutionKind.SkillCast, 30050501));
        Assert.Equal(0, candidate.Count(MobaExecutionKind.DamageApply, 30050501));

        static void EndUncoveredContinuous(Battle battle)
        {
            var manager = battle.Services.Resolve<MobaContinuousManager>();
            foreach (var instance in manager.GetAllContinuous())
                if (instance is not MobaMotionContinuousRuntime) instance.End(ContinuousEndReason.Interrupted);
        }

        static FixedDeltaMotionExactState[] ReadMotion(Battle battle) => battle.ReadCasterMotion().Pipeline.CaptureSourceOrder()
            .Where(source => source.IsActive && source is FixedDeltaMotionSource or MobaCollisionDashMotionSource)
            .Select(source => source is FixedDeltaMotionSource delta ? delta.CaptureExactState() :
                ((MobaCollisionDashMotionSource)source).CaptureExactMotion()).ToArray();
    }

    [Theory]
    [InlineData(3f)]
    [InlineData(8f)]
    public void R_rebuilds_in_flight_state_sync_baseline_for_actual_travel(float distance)
    {
        using var battle = new Battle();
        var cues = battle.Services.Resolve<MobaPresentationCueSnapshotService>();
        var links = battle.Services.Resolve<MobaProjectileLinkService>();
        const string cueKind = "projectile.flight_arc";
        battle.Cast(4, new Vec3(100, 0, 100 + distance));
        battle.Until(() =>
        {
            var active = new List<MobaProjectileLinkDiagnostics>();
            links.CopyDiagnosticsTo(active);
            return active.Any(link => link.Source.ProjectileConfigId == 32050501);
        });

        battle.Setup.Tick(1);
        var inFlight = Assert.Single(ReadBaseline(), entry => entry.CueKind == cueKind);
        Assert.Equal(PresentationCueSnapshotKind.ActiveBaseline, (PresentationCueSnapshotKind)inFlight.SnapshotKind);
        Assert.False(string.IsNullOrWhiteSpace(inFlight.RequestKey));
        Assert.Equal(90035013, inFlight.VfxId);
        var travel = Assert.Single(inFlight.Parameters, p => p.Key == PresentationCueParameterKeys.ProjectileFlightDistance).FloatValue;
        Assert.Equal(100 + distance - inFlight.Positions[2], travel, .02f);
        Assert.Equal(1.25f, Assert.Single(inFlight.Parameters, p => p.Key == PresentationCueParameterKeys.ProjectileFlightArcHeight).FloatValue);
        Assert.True(links.TryGetProjectileId(inFlight.TargetActorId, out var id));
        Assert.True(battle.Services.Resolve<IProjectileService>().TryGetRuntimeState(id, out var projectile));
        Assert.InRange(projectile.Position.Z - inFlight.Positions[2], .01f, travel - .01f);

        battle.Setup.TickMilliseconds(2000);
        var finished = ReadBaseline();
        Assert.DoesNotContain(finished, entry => entry.CueKind == cueKind);
        Assert.Equal(PresentationCueSnapshotKind.ActiveBaselineEnd, (PresentationCueSnapshotKind)finished[^1].SnapshotKind);

        MobaPresentationCueSnapshotEntry[] ReadBaseline()
        {
            Assert.True(cues.TryCaptureStateSyncBaseline(battle.Services.Resolve<IFrameTime>().Frame, out var snapshot));
            return MobaPresentationCueSnapshotCodec.Deserialize(snapshot.Payload);
        }

    }

    [Fact]
    public void R_explodes_at_aim_point_and_pushes_targets_radially_away()
    {
        using var b = new Battle();
        var left = b.Spawn("left", 1001, 2, 98, 106);
        var right = b.Spawn("right", 1001, 2, 102, 106);
        var center = b.Spawn("center", 1001, 2, 100, 106);
        b.Set(b.Caster, "MAGIC_ATTACK", 100);
        b.Setup.Tick(2);
        var hp = b.Setup.GetActorHp(left);
        b.Cast(4, new Vec3(100, 0, 106));
        b.Setup.TickMilliseconds(1800);
        Assert.True(hp - b.Setup.GetActorHp(left) > 279.98f, b.Dump());
        Assert.InRange(hp - b.Setup.GetActorHp(left), 279.98f, 280.02f);
        Assert.InRange(hp - b.Setup.GetActorHp(right), 279.98f, 280.02f);
        Assert.True(b.Setup.GetActorPosition(left).X < 97f);
        Assert.True(b.Setup.GetActorPosition(right).X > 103f);
        Assert.True(b.Setup.GetActorPosition(center).Z > 107f, "Coincident center must use the frozen aim direction.");
        Assert.Equal(3, b.Count(MobaExecutionKind.DamageApply, 30050501));
    }

    [Fact]
    public void Q_flight_rejects_recast_then_barrel_survives_owner_movement_and_another_skill()
    {
        using var b = new Battle();
        var target = b.Spawn("target", 1001, 2, 100, 106);
        b.Setup.Tick(2);
        b.Cast(1, new Vec3(100, 0, 106));
        b.Setup.TickMilliseconds(300);
        Assert.Equal(1, b.Param(4));
        var gates = b.Services.Resolve<IMobaTagBehaviorGateQueryService>();
        Assert.True(gates.TryIsBlocked(b.Caster, moba_luban.MobaTagBehaviorGate.Move, out var moveBlocked));
        Assert.True(gates.TryIsBlocked(b.Caster, moba_luban.MobaTagBehaviorGate.Turn, out var turnBlocked));
        Assert.False(moveBlocked);
        Assert.False(turnBlocked);
        var mana = b.Setup.GetActorMana(b.Caster);
        Assert.False(b.TryCast(b.Caster, 1, new Vec3(100, 0, 108), 0).Success);
        Assert.Equal(mana, b.Setup.GetActorMana(b.Caster));
        b.Until(() => b.Areas(42050201).Count == 1);
        b.Setup.TickMilliseconds(800);
        b.Setup.MoveScenarioActor(b.Caster, new MobaAcceptanceVector3Expectation { x = 110, z = 100 });
        b.Cast(2, new Vec3(110, 0, 100));
        b.Setup.TickMilliseconds(1300);
        Assert.Equal(2, b.Param(4));
        Assert.Equal(1, b.Param(5));
        Assert.Single(b.Areas(42050201));
        b.Setup.TickMilliseconds(3000);
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
        Assert.True(b.Setup.GetActorHp(target) < b.Setup.GetActorMaxHp(target));
        Assert.Equal(0, b.Param(4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Q_owner_death_cleans_flight_or_deployed_barrel_without_explosion(bool deployed)
    {
        using var b = new Battle();
        var enemy = b.Spawn("target", 1001, 2, 100, 106);
        b.Setup.Tick(2);
        b.Cast(1, new Vec3(100, 0, 106));
        if (deployed) b.Until(() => b.Areas(42050201).Count == 1);
        else b.Setup.TickMilliseconds(300);
        var lethal = new AttackInfo { AttackerActorId = enemy, TargetActorId = b.Caster, DamageType = DamageType.True,
            ReasonKind = DamageReasonKind.Skill, ReasonParam = 1 };
        lethal.BaseDamage.FixedBaseValue = Fixed64.FromInt32(10000);
        Assert.NotNull(b.Services.Resolve<MobaCombatEffectService>().DealDamage(lethal));
        b.Setup.Tick(2);
        Assert.Empty(b.Areas(42050201));
        Assert.True(b.Barrels().Count == 0, b.Dump());
        Assert.Equal(0, b.Param(4));
        b.Setup.TickMilliseconds(5500);
        Assert.Empty(b.Areas(42050201));
        Assert.Equal(0, b.Param(4));
        Assert.Equal(0, b.Count(MobaExecutionKind.DamageApply, 30050201));
    }

    [Fact]
    public void Q_owner_death_during_tail_removes_bucket_without_another_explosion()
    {
        using var b = new Battle();
        var enemy = b.Spawn("target", 1001, 2, 100, 106);
        b.Cast(1, new Vec3(100, 0, 106));
        b.Until(() => b.Areas(42050201).Count == 1);
        b.Setup.TickMilliseconds(700);
        b.Cast(1, Vec3.Zero);
        b.Until(() => b.Count(MobaExecutionKind.DamageApply, 30050201) == 1);
        Assert.Single(b.Barrels());
        var lethal = new AttackInfo { AttackerActorId = enemy, TargetActorId = b.Caster, DamageType = DamageType.True,
            ReasonKind = DamageReasonKind.Skill, ReasonParam = 1 };
        lethal.BaseDamage.FixedBaseValue = Fixed64.FromInt32(10000);
        b.Services.Resolve<MobaCombatEffectService>().DealDamage(lethal);
        b.Setup.Tick(2);
        Assert.True(b.Barrels().Count == 0, b.Dump());
        b.Setup.TickMilliseconds(1000);
        Assert.Equal(1, b.Count(MobaExecutionKind.DamageApply, 30050201));
    }

    [Fact]
    public void W_locks_motion_and_facing_until_empowerment_then_moves_during_tail()
    {
        using var battle = new Battle();
        battle.Cast(2, Vec3.Zero);
        battle.SetMove(1f, 0f);
        var locked = battle.Transform;
        Assert.True(battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Move));
        Assert.True(battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Turn));
        battle.Setup.TickMilliseconds(900);
        Assert.Equal(locked.Position, battle.Transform.Position);
        battle.Turn(new Vec3(1f, 0f, 0f));
        Assert.Equal(locked.Rotation, battle.Transform.Rotation);
        Assert.Equal(locked.Position.X, battle.ReadPublishedTransform().X);
        Assert.Equal(locked.Forward.Z, battle.ReadPublishedTransform().ForwardZ);
        Assert.Equal(0f, battle.Param(5));

        battle.Until(() => battle.Param(5) == 1);
        Assert.False(battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Move));
        Assert.False(battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Turn));
        battle.Setup.Tick(1);
        Assert.True(battle.Services.Resolve<SkillCastCoordinator>().TryGetRunningBySlot(battle.Caster, 2, out _));
        Assert.True(battle.Transform.Position.X > locked.Position.X);
        battle.Turn(new Vec3(1f, 0f, 0f));
        Assert.NotEqual(locked.Rotation, battle.Transform.Rotation);
        var pose = battle.ReadPublishedTransform();
        Assert.Equal(battle.Transform.Position.X, pose.X);
        Assert.Equal(battle.Transform.Forward.X, pose.ForwardX);
    }

    [Fact]
    public void W_frame_checkpoint_rebinds_in_flight_gate_and_replays_release()
    {
        using var battle = new Battle();
        battle.Cast(2, Vec3.Zero);
        battle.Setup.TickMilliseconds(900);
        var coordinator = battle.CreateRollbackCoordinator();
        var frame = battle.Frame;
        Assert.True(coordinator.CaptureAndStore(frame));
        var expected = new List<(bool Move, bool Turn, float Empowered)>();
        for (var step = 0; step < 6; step++)
        {
            battle.Setup.Tick(1);
            expected.Add((battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Move),
                battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Turn), battle.Param(5)));
        }
        Assert.Contains((false, false, 1f), expected);
        battle.Restore(coordinator, frame);
        Assert.True(battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Move));
        Assert.True(battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Turn));
        Assert.Equal(0f, battle.Param(5));
        foreach (var step in expected)
        {
            battle.Setup.Tick(1);
            Assert.Equal(step, (battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Move),
                battle.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Turn), battle.Param(5)));
        }
    }

    [Fact]
    public void W_cancel_before_drink_completes_does_not_grant_empowerment()
    {
        using var b = new Battle();
        b.Cast(2, Vec3.Zero);
        b.Setup.TickMilliseconds(500);
        Assert.True(b.Services.Resolve<SkillCastCoordinator>().CancelBySlot(b.Caster, 2));
        Assert.False(b.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Move));
        Assert.False(b.IsGateBlocked(moba_luban.MobaTagBehaviorGate.Turn));
        b.Setup.TickMilliseconds(1200);
        Assert.Equal(0, b.Param(5));
        Assert.Equal(0, b.Setup.CountActorBuffs(b.Caster, 30050391));
        Assert.Equal(1, b.Setup.CountActorBuffs(b.Caster, 30050381));
        b.Setup.TickMilliseconds(1000);
        Assert.Equal(0, b.Setup.CountActorBuffs(b.Caster, 30050381));
    }

    [Fact]
    public void W_shield_absorbed_attack_still_consumes_empowerment_and_splashes()
    {
        using var b = new Battle();
        var target = b.Spawn("target", 1001, 2, 100, 101);
        var splash = b.Spawn("splash", 1001, 2, 101, 101);
        b.Setup.Tick(2);
        b.Services.Resolve<MobaShieldService>().AddShield(target, new ShieldLayer
        {
            ShieldId = 900001, SourceActorId = target, OwnerActorId = target, TargetActorId = target,
            CurrentValue = Fixed64.FromInt32(5000), MaxValue = Fixed64.FromInt32(5000), InitialValue = Fixed64.FromInt32(5000),
            AbsorbRatio = Fixed64.One, DamageTypeMask = 7, ExpireFrame = int.MaxValue,
            StackingPolicy = ShieldStackingPolicy.Independent, ConsumePolicy = ShieldConsumePolicy.PriorityThenOldest,
        });
        b.Cast(2, Vec3.Zero);
        b.Setup.TickMilliseconds(1300);
        b.Cast(5, new Vec3(100, 0, 101), target);
        b.Setup.TickMilliseconds(1800);
        Assert.Equal(b.Setup.GetActorMaxHp(target), b.Setup.GetActorHp(target));
        Assert.True(b.Setup.GetActorHp(splash) < b.Setup.GetActorMaxHp(splash));
        Assert.Equal(0, b.Param(5));
        Assert.Equal(0, b.Setup.CountActorBuffs(b.Caster, 30050391));
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(1f, 0f)]
    public void E_direction_only_empty_cast_moves_six_units_and_keeps_full_cooldown(float dx, float dz)
    {
        using var b = new Battle();
        b.CastDirection(3, new Vec3(dx, 0f, dz));
        var original = b.CooldownEnd(3);
        b.Setup.TickMilliseconds(1600);
        Assert.Equal(original, b.CooldownEnd(3));
        Assert.Equal(0, b.Count(MobaExecutionKind.DamageApply, 30050401));
        Assert.InRange(b.Setup.GetActorPosition(b.Caster).Z, 100f + 6f * dz - .05f, 100f + 6f * dz + .05f);
        Assert.InRange(b.Setup.GetActorPosition(b.Caster).X, 100f + 6f * dx - .05f, 100f + 6f * dx + .05f);
    }

    private sealed class Battle : IDisposable
    {
        private readonly ConsoleBattleBootstrapper bootstrap;
        public LiveSimSetupActionExecutor Setup { get; }
        public int Caster { get; }
        public AbilityKit.Ability.World.DI.IWorldResolver Services => bootstrap.RuntimeServices!;
        public Battle(float? targetPosition = null, bool annie = false)
        {
            var player = annie ? "annie" : "jhin";
            var config = targetPosition is { } position
                ? new BattleStartConfig
                {
                    PlayerId = player,
                    Players = new List<PlayerConfig>
                    {
                        annie
                            ? CreatePlayer(player, 3003, 2, position, 30030101, 30030201, 30030301, 30030401, 30030501)
                            : CreatePlayer(player, 3001, 2, position, 30010601, 30010101, 30010201, 30010301, 30010401),
                        CreatePlayer("gragas", 3005, 1, 100f, 30050101, 30050201, 30050301, 30050401, 30050501)
                    }
                }
                : BattleStartConfig.CreateDefault();
            bootstrap = new ConsoleBattleBootstrapper(config, additionalModules: new[] { new MobaTraceAdapterModule() });
            bootstrap.Initialize(); bootstrap.Start();
            for (var i = 0; i < 8 && bootstrap.Context.EcsWorld == null; i++) bootstrap.Tick();
            bootstrap.SetupBattle();
            for (var i = 0; i < 10; i++) bootstrap.Tick();
            Setup = new LiveSimSetupActionExecutor(bootstrap);
            Caster = targetPosition.HasValue ? FindPlayer("gragas") : Spawn("caster", 3005, 1, 100, 100);
            Setup.Tick(2);
        }

        public int FindPlayer(string playerId)
        {
            Assert.True(Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId(playerId), out var actorId));
            return actorId;
        }

        internal static EntitasWorld CreateColdStateSyncWorld()
        {
            var config = new BattleStartConfig
            {
                PlayerId = "annie",
                SyncMode = SyncMode.SnapshotAuthority,
                Players =
                [
                    CreatePlayer("annie", 3003, 2, 103f, 30030101, 30030201, 30030301, 30030401, 30030501),
                    CreatePlayer("gragas", 3005, 1, 100f, 30050101, 30050201, 30050301, 30050401, 30050501),
                ],
            };
            var builder = WorldServiceContainerFactory.CreateWithAttributes(WorldServiceProfile.All,
                [typeof(WorldServiceContainerFactory).Assembly, typeof(MobaWorldBootstrapModule).Assembly], ["AbilityKit"]);
            builder.AddModule(new ConsoleConfigModule());
            builder.RegisterInstance(config.BuildLaunchSpec().ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            builder.TryRegister<IFrameTime>(WorldLifetime.Singleton, _ => new FrameTime());
            var options = new WorldCreateOptions(new WorldId("gragas-annie-cold-candidate"), MobaBattleWorldBlueprint.Type)
                { ServiceBuilder = builder };
            new MobaBattleWorldBlueprint().Configure(options);
            var world = new EntitasWorld(options);
            try { world.Initialize(); return world; }
            catch { world.Dispose(); throw; }
        }

        private static PlayerConfig CreatePlayer(string playerId, int hero, int team, float z, int basicAttack, params int[] skills) => new()
        {
            PlayerId = playerId, HeroId = hero, AttributeTemplateId = hero, Level = 1, TeamId = team,
            PositionX = 100f, PositionZ = z, EnableBrainOnSpawn = false,
            BasicAttackSkillId = basicAttack, SkillIds = new List<int>(skills)
        };

        public int Spawn(string alias, int hero, int team, float x, float z)
        {
            Setup.Execute(new MobaAcceptanceSetupActionExpectation { action = "spawn_actor", alias = alias,
                heroId = hero, attributeTemplateId = hero, playerId = "gragas_" + alias, teamId = team,
                position = new MobaAcceptanceVector3Expectation { x = x, z = z } });
            Assert.True(Setup.TryGetActorId(alias, out var id));
            Setup.DisableActorBrain(id);
            Set(id, "MAGIC_DEFENSE", 0); Set(id, "PHYSICS_DEFENSE", 0);
            Set(id, "PER_SECOND_BLOOD_R", 0); Set(id, "PER_SECOND_MANA_R", 0);
            Set(id, "MANA_REGEN_PER_SECOND", 0);
            return id;
        }
        public void Set(int id, string key, float value) => Setup.SetScenarioActorAttribute(id, key, value);
        public void Cast(int slot, Vec3 point, int target = 0)
        {
            var result = TryCast(Caster, slot, point, target);
            Assert.True(result.Success, result.FailReason + "\n" + Dump());
        }
        public MobaSkillCastResult TryCast(int actor, int slot, Vec3 point, int target) => Services.Resolve<SkillCastCoordinator>()
            .TryCastBySlot(actor, slot, point, Vec3.Forward, target);
        public void CastDirection(int slot, Vec3 direction)
        {
            var result = Services.Resolve<SkillCastCoordinator>().TryCastBySlot(Caster, slot, Vec3.Zero, direction, 0);
            Assert.True(result.Success, result.FailReason + "\n" + Dump());
        }
        public List<MobaAreaRuntimeInfo> Areas(int template)
        {
            var list = new List<MobaAreaRuntimeInfo>();
            Services.Resolve<MobaAreaRuntimeService>().TryGetAreas(list, Caster, template);
            return list;
        }
        public List<int> Barrels()
        {
            var links = new List<MobaProjectileLinkDiagnostics>();
            Services.Resolve<MobaProjectileLinkService>().CopyDiagnosticsTo(links);
            return links.Where(l => l.Source.ProjectileConfigId == 32050201 && l.Source.SourceActorId == Caster)
                .Select(l => l.ActorId).ToList();
        }
        public string ProjectilePhase(int actor) => Actor(actor).actorStateMachine.Runtime.State.ActiveStatePath.TrimStart('/');
        public void RoundtripProjectilePhase(int actorId)
        {
            var frame = Services.Resolve<IFrameTime>().Frame;
            var projectiles = Services.Resolve<IProjectileService>();
            var runtime = Actor(actorId).actorStateMachine.Runtime;
            var source = runtime.CaptureSnapshot();
            var checkpoint = projectiles.ExportRollback(frame);
            var casts = Services.Resolve<MobaSkillCastRuntimeService>();
            var castState = casts.CaptureRollbackSnapshot();
            // Exercise the public module restore paths while the existing actor,
            // source context and Area bindings still belong to the same world.
            // Structural world rollback has separate lifecycle/roster preflight.
            runtime.Tick(new FrameIndex(frame.Value + 1), .1f);
            projectiles.Tick(frame.Value + 1, .1f);
            projectiles.ImportRollback(frame, checkpoint);
            casts.RestoreRollbackSnapshot(castState);
            runtime.RestoreSnapshot(source);
            Assert.Equal(source.State.ActiveStatePath, runtime.State.ActiveStatePath);
            Assert.Equal(source.State.EnteredFrame, runtime.State.EnteredFrame);
            Assert.Equal(source.State.DurationSeconds, runtime.State.DurationSeconds);
            Assert.Equal(checkpoint, projectiles.ExportRollback(frame));
        }
        public int Count(MobaExecutionKind kind, int config) => Services.Resolve<MobaTraceRegistry>()
            .GetNodesByKind((int)kind).Count(n => n.Metadata?.ConfigId == config);
        public float Speed(int actor) => new MobaAttrs(Actor(actor)).MoveSpeed;
        public bool IsStunned(int actor)
        {
            var gates = Services.Resolve<IMobaTagBehaviorGateQueryService>();
            Assert.True(gates.TryIsBlocked(actor, moba_luban.MobaTagBehaviorGate.Move, out var move));
            Assert.True(gates.TryIsBlocked(actor, moba_luban.MobaTagBehaviorGate.Cast, out var cast));
            Assert.Equal(move, cast);
            return move;
        }
        private ActorEntity Actor(int id)
        {
            Assert.True(Services.Resolve<MobaActorLookupService>().TryGetActorEntity(id, out var actor));
            return actor;
        }
        public float Param(int id) => Actor(Caster).characterHfsm.Runtime.ResolveParameter(id);
        public Transform3 Transform => Actor(Caster).transform.Value;
        public MotionComponent ReadCasterMotion() => Actor(Caster).motion;
        public void SetMove(float dx, float dz) => Actor(Caster).ReplaceMoveInput(dx, dz);
        public void Turn(Vec3 forward) => new MobaBrainEntityManager(Services.Resolve<MobaActorRegistry>(),
            Services.Resolve<MobaCombatRulesService>().CanTurn).SetForward(Caster, forward);
        public MobaActorTransformSnapshotEntry ReadPublishedTransform()
        {
            var snapshots = new List<WorldStateSnapshot>();
            Services.Resolve<IMobaBattleRuntimePort>().CollectSnapshots(Frame, snapshots);
            var transform = Assert.Single(snapshots, snapshot => snapshot.OpCode == MobaOpCodes.Snapshot.ActorTransform);
            var entries = MobaActorTransformSnapshotCodec.Deserialize(transform.Payload);
            return Assert.Single(entries, entry => entry.ActorId == Caster);
        }
        public bool IsGateBlocked(moba_luban.MobaTagBehaviorGate gate)
        {
            Assert.True(Services.Resolve<IMobaTagBehaviorGateQueryService>().TryIsBlocked(Caster, gate, out var blocked));
            return blocked;
        }
        public FrameIndex Frame => new FrameIndex(bootstrap.Context.LastFrame);
        private IWorld World => (IWorld)typeof(ConsoleBattleBootstrapper)
            .GetField("_runtimeWorld", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bootstrap)!;
        public RollbackCoordinator CreateRollbackCoordinator() =>
            new RollbackCoordinator(MobaRollbackRegistryBuilder.Create(World), new RollbackSnapshotRingBuffer(2));
        public void Restore(RollbackCoordinator coordinator, FrameIndex frame) =>
            Assert.True(bootstrap.TryRestoreSimulationFrame(coordinator, frame, out var result), result.ToString());
        public long CooldownEnd(int slot) => Actor(Caster).skillLoadout.ActiveSkills[slot - 1].CooldownEndTimeMs;
        public void Until(Func<bool> condition)
        {
            for (var i = 0; i < 240 && !condition(); i++) Setup.Tick(1);
            Assert.True(condition(), "Expected configured runtime result was not produced. " + Dump());
        }
        public string Dump(int? actorId = null) => "Barrels: " + string.Join(",", Barrels().Select(id => {
            var links = Services.Resolve<MobaProjectileLinkService>(); links.TryGetProjectileId(id, out var p);
            return id + " active=" + Services.Resolve<IProjectileService>().TryGetRuntimeState(p, out _) + " phase=" + ProjectilePhase(id);
        })) + "\n" + string.Join("\n", Services.Resolve<IMobaBattleDiagnosticsService>().GetWarningsSnapshot().Select(w => w.Message)) + "\n" + string.Join("\n", Enum.GetValues<MobaExecutionKind>().SelectMany(k => Services.Resolve<MobaTraceRegistry>()
            .GetNodesByKind((int)k)).Where(n => n.Metadata?.SourceActorId == (actorId ?? Caster)).Select(n => n.Metadata?.ToDisplayString()));
        public void Dispose() => bootstrap.Dispose();
    }
}

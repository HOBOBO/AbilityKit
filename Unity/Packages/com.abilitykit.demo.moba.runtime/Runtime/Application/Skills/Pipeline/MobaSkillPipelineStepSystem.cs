using System;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Services.Area;

namespace AbilityKit.Demo.Moba.Systems
{
    [WorldSystem(order: MobaSystemOrder.SkillPipelines, Phase = WorldSystemPhase.Execute)]
    public sealed class MobaSkillPipelineStepSystem : WorldSystemBase
    {
        private SkillCastCoordinator _skills;
        private IWorldClock _clock;
        private MobaCombatRulesService _combatRules;
        private MobaBuffService _buffs;
        private MobaSkillCastRuntimeService _casts;
        private IProjectileGameplay _projectiles;
        private MobaAreaRuntimeService _areas;
        private readonly System.Collections.Generic.List<SkillPipelineRunner.RunningSnapshot> _running =
            new System.Collections.Generic.List<SkillPipelineRunner.RunningSnapshot>();

        private MobaWorldSystemServices _systemServices;
        private global::Entitas.IGroup<global::ActorEntity> _group;

        public MobaSkillPipelineStepSystem(global::Entitas.IContexts contexts, IWorldResolver services)
            : base(contexts, services)
        {
        }

        protected override void OnInit()
        {
            Services.TryResolve(out _skills);
            Services.TryResolve(out _clock);
            Services.TryResolve(out _combatRules);
            Services.TryResolve(out _buffs);
            Services.TryResolve(out _casts);
            Services.TryResolve(out _projectiles);
            Services.TryResolve(out _areas);
            _systemServices = MobaWorldSystemExecution.Resolve(Services);
            _group = Contexts.Actor().GetGroup(ActorMatcher.AllOf(ActorComponentsLookup.ActorId));
        }

        protected override void OnExecute()
        {
            if (_skills == null || _clock == null || _group == null)
                MobaWorldSystemExecution.Require(
                    false,
                    Services,
                    nameof(MobaSkillPipelineStepSystem),
                    "skill.pipeline.step",
                    "SkillCastCoordinator, IWorldClock and actor group",
                    $"hasSkills={_skills != null}, hasClock={_clock != null}, hasGroup={_group != null}");

            if (_clock.DeltaTime <= 0f)
            {
                MobaWorldSystemExecution.Warn(
                    in _systemServices,
                    "skill.pipeline.invalidDeltaTime",
                    $"[MobaSkillPipelineStepSystem] Skip execute: deltaTime={_clock.DeltaTime:0.####}");
                return;
            }

            var entities = _group.GetEntities();
            if (entities == null || entities.Length == 0)
            {
                MobaWorldSystemExecution.Warn(
                    in _systemServices,
                    "skill.pipeline.emptyGroup",
                    "[MobaSkillPipelineStepSystem] Skip execute: actor group empty.");
                return;
            }

            var start = _systemServices.StartTimestamp;
            var stepped = 0;
            for (int i = 0; i < entities.Length; i++)
            {
                var e = entities[i];
                if (e == null || !e.hasActorId) continue;
                var actorId = e.actorId.Value;
                try
                {
#if NET10_0_OR_GREATER
                    using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.skill.rules"))
#endif
                    if (_combatRules != null)
                    {
                        var alive = _combatRules.IsAlive(actorId);
                        var actorResult = _combatRules.CanCastSkill(actorId, 0UL);
                        if (!actorResult.Passed && actorResult.Failure != MobaCombatRuleFailure.Dead)
                        {
                            _skills.CancelAll(actorId);
                        }
                        _running.Clear();
                        _skills.FillRunningSnapshots(actorId, _running);
                        foreach (var running in _running)
                            // Continuous ages later in this frame. Its deadline must win
                            // before a same-frame Timeline submission, without a second clock.
                            if (!_skills.CheckCombatRules(actorId, running.SkillId, admission: false,
                                permissionAdvanceSeconds: _clock.DeltaTime).Passed)
                                _skills.CancelBySkillId(actorId, running.SkillId);
                        if (!alive)
                        {
                            EndDeadActorEffects(actorId, e);
                        }
                    }
#if NET10_0_OR_GREATER
                    using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.skill.step"))
#endif
                        _skills.Step(actorId);
                    // A short pipeline can complete after its launch trigger has
                    // advanced an HFSM parameter. Re-evaluate at the cast
                    // completion boundary so the runner's authoritative cast
                    // context is cleared before ready-slot conditions are tested.
                    // The state transition remains parameter-driven; this is
                    // only the generic cast-to-HFSM synchronization point.
#if NET10_0_OR_GREATER
                    using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.skill.reevaluate"))
#endif
                        MobaCharacterHfsmParameterActionRuntime.Reevaluate(Services, actorId);
                    stepped++;
                }
                catch (Exception ex)
                {
                    MobaWorldSystemExecution.HandleException(
                        in _systemServices,
                        ex,
                        nameof(MobaSkillPipelineStepSystem),
                        "skill.pipeline.step",
                        actorId: actorId);
                }
            }

#if NET10_0_OR_GREATER
            using var diagnostics = AbilityKit.Diagnostics.ThreadStage.Begin("moba.skill.diagnostics");
#endif
            MobaWorldSystemExecution.Sample(in _systemServices, "moba.skill.pipeline.actorCandidates", entities.Length);
            MobaWorldSystemExecution.Sample(in _systemServices, "moba.skill.pipeline.stepped", stepped);
            MobaWorldSystemExecution.RecordDuration(
                in _systemServices,
                MobaBattleDiagnosticMetric.SkillPipelineStep,
                start,
                MobaBattleDiagnosticsDefaults.SkillPipelineStepWarnMs);
        }

        private void EndDeadActorEffects(int actorId, global::ActorEntity actor)
        {
            _casts?.EndOwnerChildChannels(actorId, DespawnOwnedChild);
            var permission = actor.hasCharacterHfsm ? actor.characterHfsm.Runtime?.DeathCasting : null;
            _buffs?.EndAllForActor(actorId, MobaExecutionEndReason.Dead,
                permission == null ? null : buff => permission.PreserveOnDeath(actor, buff));
        }

        private void DespawnOwnedChild(MobaSkillRuntimeChildRef child)
        {
            if (child.Kind == MobaSkillRuntimeChildKind.Projectile)
                _projectiles?.Despawn(new ProjectileId((int)child.ChildId),
                    Services.Resolve<AbilityKit.Ability.FrameSync.IFrameTime>().Frame.Value, ProjectileExitReason.Manual);
            else if (child.Kind == MobaSkillRuntimeChildKind.Area)
                _areas?.DespawnArea((int)child.ChildId);
        }
    }
}



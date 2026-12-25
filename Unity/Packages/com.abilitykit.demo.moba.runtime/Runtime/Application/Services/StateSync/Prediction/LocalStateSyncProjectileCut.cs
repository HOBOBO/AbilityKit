using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.Collision;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Util.Converter;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Game.Flow
{
    internal readonly struct LocalStateSyncFlightObservation
    {
        internal readonly int ProjectileId, ActorId, EntityVersion, LifetimeFramesLeft;
        internal readonly long DistanceLeftRaw;
        internal readonly Transform3 Pose;

        internal LocalStateSyncFlightObservation(ProjectileService.LocalFlightCut flight, int actorId, int version, Transform3 pose)
        {
            ProjectileId = flight.ActiveId.GetValueOrDefault().Value;
            ActorId = actorId;
            EntityVersion = version;
            LifetimeFramesLeft = flight.LifetimeFramesLeft;
            DistanceLeftRaw = flight.DistanceLeftRaw;
            Pose = pose;
        }
    }

    /// <summary>完整的本地零／单弹体名单；与输入终结证明独立。</summary>
    internal sealed partial class LocalStateSyncProjectileCut : ILocalStateSyncBattleRecoveryUnit
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly int _mask, _nextActorId, _version, _team, _ownerCollider;
        private readonly int? _modelId;
        private readonly Transform3 _pose;
        private readonly ProjectileService.LocalFlightCut _flight;
        private readonly MobaProjectileLinkRollbackState _links;
        private readonly MobaSkillCastRuntimeServiceSnapshot _casts;
        private readonly MobaSkillEconomyServiceSnapshot _economy;
        private readonly IReadOnlyList<MobaExecutionContextNode> _contexts;
        private readonly long _nextContext;
        private readonly int _projectileCollider;
        private readonly int _roleCount;
        internal readonly FirstHitBinding Hit;
        internal bool IsRosterFlight { get; }
        internal int? ActorId => _flight.ActiveId.HasValue ? _links.Projectiles[0].ActorId : (int?)null;

        private LocalStateSyncProjectileCut(EntitasWorld world, in LocalStateSyncCastStamp stamp, int mask, ActorEntity owner,
            int? rosterCount, FirstHitBinding hit, bool emptyDomainOnly = false)
        {
            _stamp = stamp;
            _mask = mask;
            IsRosterFlight = rosterCount.HasValue;
            _roleCount = rosterCount ?? 1;
            Hit = hit;
            _ownerCollider = ColliderOf(owner);
            var services = world.Services;
            var actors = services.Resolve<MobaActorRegistry>();
            _flight = ReadFlight(world, stamp.Scope.ActorId, mask, owner, out var projectile, _roleCount, Hit);
            _links = services.Resolve<MobaProjectileLinkService>().CaptureRollbackState();
            _nextActorId = services.Resolve<ActorIdAllocator>().NextId;
            _casts = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            _economy = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot();
            var registry = services.Resolve<MobaExecutionContextRegistry>();
            _contexts = registry.CaptureLifecycleSnapshot();
            _nextContext = registry.NextContextId;
            if (emptyDomainOnly && (projectile != null || _links.Projectiles.Length != 0 || _links.Retired.Length != 0 || _links.Launchers.Length != 0))
                throw new InvalidOperationException("执行截面只覆盖完整空弹体域。");
            if (!emptyDomainOnly && (services.Resolve<SkillCastCoordinator>().CaptureRunnerState(typed: true).Entries.Length != 0 ||
                _economy.Transactions.Length != 0 || _economy.Cooldowns.Length != 0 ||
                _economy.GlobalCooldowns.Length != 0 || _economy.KillRefunds.Length != 0 ||
                _links.Launchers.Length != 0 || _nextActorId <= stamp.Scope.ActorId ||
                _casts.Retains.Length != _links.Projectiles.Length || _casts.Runtimes.Length != _links.Projectiles.Length))
                throw new InvalidOperationException("弹体截面仅覆盖已结束施法管线和单一弹体保留引用。");

            if (projectile != null)
            {
                var entry = _links.Projectiles[0];
                _version = actors.GetEntityVersion(entry.ActorId);
                _projectileCollider = ColliderOf(projectile);
                _pose = projectile.transform.Value;
                _team = (int)projectile.team.Value;
                _modelId = projectile.hasModelId ? projectile.modelId.Value : (int?)null;
                var retained = _casts.Runtimes[0];
                var handle = new MobaSkillCastRuntimeHandle(retained.RuntimeId, retained.Generation, retained.RootContextId);
                if (_version <= 0 || entry.ActorId >= _nextActorId || !entry.Source.IsValid ||
                    entry.Source.SourceActorId != stamp.Scope.ActorId || entry.Source.InitialTargetActorId != 0 ||
                    entry.Source.ProjectileConfigId != _flight.TemplateId || !entry.Retain.IsValid ||
                    !entry.Retain.Equals(_casts.Retains[0]) || !handle.Equals(entry.Source.SkillRuntimeHandle) ||
                    !handle.Equals(entry.Retain.Runtime) || entry.Retain.Child.Kind != MobaSkillRuntimeChildKind.Projectile ||
                    entry.Retain.Child.ChildId != entry.ProjectileId || entry.Retain.Child.ContextId != entry.Source.SourceContextId ||
                    entry.Retain.Child.ConfigId != _flight.TemplateId || entry.ConfirmedKills != 0 ||
                    !retained.PipelineEnded || retained.IsEnded || retained.CasterActorId != stamp.Scope.ActorId ||
                    retained.Children.Length != 1 || !retained.Children[0].Equals(entry.Retain.Child) ||
                    !_contexts.Any(node => node.ContextId == handle.RootContextId && node.Kind == MobaExecutionKind.SkillCast &&
                        node.SourceActorId == _stamp.Scope.ActorId) ||
                    !_contexts.Any(node => node.ContextId == entry.Source.SourceContextId && !node.IsEnded &&
                        node.Kind == MobaExecutionKind.ProjectileLaunch && node.RootContextId == handle.RootContextId &&
                        node.SourceActorId == _stamp.Scope.ActorId && node.ConfigId == _flight.TemplateId))
                    throw new InvalidOperationException("弹体来源、施法身份或保留引用不完整。");
            }
        }

        internal static LocalStateSyncProjectileCut Capture(EntitasWorld world, in LocalStateSyncCastStamp stamp, int mask,
            int? rosterCount = null, FirstHitBinding hit = null, bool emptyDomainOnly = false)
        {
            var services = world.Services;
            var actors = services.Resolve<MobaActorRegistry>();
            if (services.Resolve<IFrameTime>().Frame.Value != stamp.Tick ||
                !actors.MatchesEntityVersion(stamp.Scope.ActorId, stamp.Scope.EntityVersion) ||
                !actors.TryGet(stamp.Scope.ActorId, out var owner))
                throw new InvalidOperationException("弹体截面不匹配权威 Tick 或角色生命周期。");
            if (hit != null && rosterCount != 2)
                throw new InvalidOperationException("首次命中截面需要固定的双角色名单。");
            return new LocalStateSyncProjectileCut(world, in stamp, mask, owner, rosterCount, hit, emptyDomainOnly);
        }

        internal bool Matches(in LocalStateSyncCastStamp stamp, int mask, GatewayStateSyncActorSnapshot[] actors)
        {
            if (!_stamp.Matches(in stamp) || _mask != mask || actors == null) return false;
            if (!_flight.ActiveId.HasValue) return actors.Length == _roleCount;
            if (actors.Length != _roleCount + 1) return false;
            var entry = _links.Projectiles[0];
            return actors.Any(actor => actor.ActorId == entry.ActorId && actor.Kind == (int)SpawnEntityKind.Projectile &&
                actor.Code == _flight.TemplateId && actor.TeamId == _team &&
                (!IsRosterFlight || (actor.OwnerNetId == _stamp.Scope.ActorId && actor.Hp == 0 && actor.HpMax == 0 &&
                    actor.Rotation.Equals((float)Math.Atan2(_pose.Forward.X, _pose.Forward.Z)))) &&
                new Vec3(actor.X, actor.Y, actor.Z).Equals(_pose.Position));
        }

        internal bool MatchesScope(in LocalStateSyncCastScope scope, int tick, int mask) =>
            _stamp.Tick == tick && _mask == mask && _stamp.Scope.Matches(in scope);

        internal LocalStateSyncFlightObservation? Observation => _flight.ActiveId.HasValue
            ? new LocalStateSyncFlightObservation(_flight, _links.Projectiles[0].ActorId, _version, _pose)
            : (LocalStateSyncFlightObservation?)null;

        /*
         * 网络投影的 Code 属于表现模型；本地恢复名单使用弹体模板。
         * 先核对本次领域截面的模型，再转换为既有名单校验语义。
         */
        internal GatewayStateSyncActorSnapshot[] NormalizeNetworkProjection(GatewayStateSyncActorSnapshot[] rows) =>
            rows.Select(row =>
            {
                if (row.Kind != (int)SpawnEntityKind.Projectile) return row;
                if (row.ActorId != ActorId || row.Code != (_modelId ?? 0) || row.OwnerNetId != 0)
                    throw new InvalidOperationException("网络弹体模型与同次领域身份不匹配。");
                return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                    row.VelocityX, row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, _flight.TemplateId, _stamp.Scope.ActorId);
            }).ToArray();

        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Owns => LocalStateSyncRecoveryState.Flight;
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Requires => IsRosterFlight
            ? LocalStateSyncRecoveryState.ActorBaseline : LocalStateSyncRecoveryState.NarrowBaseline;

        void ILocalStateSyncBattleRecoveryUnit.Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            if (!MatchesScope(in target.Scope, target.Tick, target.ProjectileMask))
                throw new InvalidOperationException("候选缺少匹配的独立弹体截面。");
            ValidateTarget(target.World.Services, target.Actor);
        }

        void ILocalStateSyncBattleRecoveryUnit.Import(LocalStateSyncBattleCastWorld.RecoveryContext target) =>
            Restore(target.World, target.Actor);

        private void ValidateEmptyTarget(IWorldResolver services, ActorEntity owner)
        {
            ValidateCollisionBoundary(services, _mask, owner, Hit);
            if (services.Resolve<ActorIdAllocator>().NextId > _nextActorId || ResolveProjectile(services).ActiveCount != 0 ||
                services.Resolve<MobaProjectileLinkService>().ActiveCount != 0)
                throw new InvalidOperationException("弹体候选不是空世界。");
            var collider = ColliderOf(owner);
            if (collider != _ownerCollider &&
                (!IsRosterFlight || _flight.ActiveId.HasValue || Hit != null || collider <= 0 || _ownerCollider <= 0 ||
                 !services.TryResolve<IMobaGameStartPort>(out var start) || start is not LocalStateSyncBattleCastWorld.CommittedRosterStart ||
                 !services.Resolve<MobaActorRegistry>().TryGet(_stamp.Scope.ActorId, out var bound) || !ReferenceEquals(bound, owner)))
                throw new InvalidOperationException("弹体候选缺少匹配的施法者碰撞身份。");
        }

        private void ValidateTarget(IWorldResolver services, ActorEntity owner)
        {
            ValidateEmptyTarget(services, owner);
            if (_flight.ActiveId.HasValue) ReadConfig(services, _flight.TemplateId, _mask, Hit);
        }

        internal void Restore(EntitasWorld world, ActorEntity owner)
        {
            var services = world.Services;
            var registry = services.Resolve<MobaActorRegistry>();
            var service = ResolveProjectile(services);
            var allocator = services.Resolve<ActorIdAllocator>();
            ValidateEmptyTarget(services, owner);

            IProjectileHitFilter filter = null;
            if (_flight.ActiveId.HasValue)
            {
                var entry = _links.Projectiles[0];
                var config = ReadConfig(services, _flight.TemplateId, _mask, Hit);
                filter = new MobaProjectileCollisionFilter(registry, config.HitUnitSubType);
                var spec = MobaConverter.ToProjectileActorBuildSpec(entry.ActorId, config.Id, owner, _pose.Position, _pose.Forward);
                var info = new MobaEntityInfo(entry.ActorId, spec.Info.Kind, in _pose, spec.Info.Team,
                    spec.Info.MainType, spec.Info.UnitSubType, spec.Info.OwnerPlayer, config.Id);
                var actor = ActorArchetypeFactory.Create(((global::Contexts)world.Contexts).actor, in info);
                if (_modelId.HasValue) actor.AddModelId(_modelId.Value);
                actor.isFlyingProjectileTag = true;
                registry.RegisterRestored(entry.ActorId, actor, _version);
                if (!services.Resolve<MobaEntityManager>().RegisterSilently(entry.ActorId, actor, info.Team,
                        info.MainType, info.UnitSubType, info.OwnerPlayer, publishObjectLifecycle: false))
                    throw new InvalidOperationException("弹体候选 Actor 索引恢复失败。");
                if (!services.Resolve<MobaActorSpawnService>().TryRegisterCollision(actor))
                    throw new InvalidOperationException("弹体候选碰撞形状恢复失败。");
                /*
                 * 无命中依赖的隔离层不保存弹体 ColliderId 引用，候选使用自己的局部注册身份。
                 * 权威经过先前弹体清理后注册游标可以不同；稳定身份仍由 Actor／Projectile 绑定。
                 * 首次命中切片有碰撞身份依赖，继续保持原来的严格注册序列合同。
                 */
                if (IsRosterFlight && Hit != null && ColliderOf(actor) != _projectileCollider)
                    throw new InvalidOperationException("弹体候选的碰撞注册次序与权威不符。");
            }

            if (Hit == null)
                service.RestoreLocalFlightCut(new FrameIndex(_stamp.Tick), _flight, _mask, filter, ColliderOf(owner));
            else
                service.RestoreLocalFirstHitFlightCut(new FrameIndex(_stamp.Tick), _flight, _mask, filter, ColliderOf(owner));
            if (!IsRosterFlight)
            {
                services.Resolve<MobaExecutionContextRegistry>().RestoreLocalRegistry(_contexts, _nextContext);
                services.Resolve<MobaSkillCastRuntimeService>().RestoreRollbackSnapshot(in _casts);
                services.Resolve<MobaSkillEconomyService>().RestoreRollbackSnapshot(in _economy);
                allocator.Reset(_nextActorId);
            }
            services.Resolve<MobaProjectileLinkService>().RestoreRollbackState(_links);
        }

        internal static ProjectileService.LocalFlightCut ReadFlight(EntitasWorld world, int ownerId, int mask,
            ActorEntity owner, out ActorEntity projectile, int roleCount = 1, FirstHitBinding hit = null)
        {
            projectile = null;
            var services = world.Services;
            ValidateCollisionBoundary(services, mask, owner, hit);
            var actors = services.Resolve<MobaActorRegistry>();
            var links = services.Resolve<MobaProjectileLinkService>();
            MobaProjectileCollisionFilter captured = null;
            var service = ResolveProjectile(services);
            var frame = services.Resolve<IFrameTime>().Frame;
            bool IsMobaFilter(IProjectileHitFilter filter) => (captured = filter as MobaProjectileCollisionFilter) != null;
            var flight = hit == null ? service.CaptureLocalFlightCut(frame, mask, IsMobaFilter, ColliderOf(owner)) :
                service.CaptureLocalFirstHitFlightCut(frame, mask, IsMobaFilter, ColliderOf(owner));
            if (actors.CopyActorIdsInOrder().Count != roleCount + (flight.ActiveId.HasValue ? 1 : 0) ||
                links.ActiveCount != (flight.ActiveId.HasValue ? 1 : 0))
                throw new InvalidOperationException("世界名单超出单施法者弹体覆盖。");
            if (flight.ActiveId is { } id)
            {
                var config = ReadConfig(services, flight.TemplateId, mask, hit);
                if (captured == null || !captured.MatchesLocalFlight(actors, config.HitUnitSubType) || flight.OwnerId != ownerId ||
                    !links.TryGetActorId(id, out var actorId) || actorId == ownerId ||
                    !actors.TryGet(actorId, out projectile) || !projectile.isFlyingProjectileTag ||
                    !projectile.hasTransform || !projectile.hasCollisionLayer ||
                    projectile.hasActorStateMachine || !projectile.hasCollisionId || projectile.hasOwnerLink ||
                    (projectile.collisionLayer.Mask & mask) != 0)
                    throw new InvalidOperationException("单弹体名单与正式飞行 Actor 不匹配。");
            }
            return flight;
        }

        private static int ColliderOf(ActorEntity owner) => owner.hasCollisionId ? owner.collisionId.Value.Value : 0;

        private static ProjectileService ResolveProjectile(IWorldResolver services) =>
            services.Resolve<IProjectileService>() as ProjectileService ??
            throw new InvalidOperationException("本地截面需要正式弹体服务。");

        private static void ValidateCollisionBoundary(IWorldResolver services, int mask, ActorEntity owner, FirstHitBinding hit)
        {
            if (mask == 0 || (mask & (mask - 1)) != 0 ||
                services.Resolve<ICollisionService>().World is not ICollisionShapeSnapshotSource source)
                throw new InvalidOperationException("本地弹体需要可检查的单一隔离碰撞层。");
            var shapes = new List<CollisionShapeState>();
            source.CaptureShapes(mask, shapes);
            var target = hit == null ? 0 : ColliderOf(hit.ResolveTarget(services, owner));
            var ignored = hit == null ? 0 : ColliderOf(owner);
            if (shapes.Exists(shape => (mask & (1 << shape.LayerId)) != 0 && shape.Id.Value != target && shape.Id.Value != ignored) ||
                (hit != null && (target <= 0 || target == ignored || !shapes.Exists(shape =>
                    shape.Id.Value == target && (mask & (1 << shape.LayerId)) != 0))))
                throw new InvalidOperationException("弹体碰撞层包含未覆盖成员或缺少目标。");
        }

        private static ProjectileMO ReadConfig(IWorldResolver services, int id, int mask, FirstHitBinding hit)
        {
            if (!services.Resolve<MobaConfigDatabase>().TryGetProjectile(id, out var config) || config == null ||
                config.CollisionLayerMask != mask || config.CollisionRules.Count != 0 ||
                (hit == null ? config.OnHitEffectId != 0 : !hit.Matches(services, config)) ||
                config.OnSpawnTriggerIds.Length != 0 || config.OnHitTriggerIds.Length != 0 ||
                config.OnTickTriggerIds.Length != 0 || config.OnExitTriggerIds.Length != 0 ||
                config.OnArrivalTriggerIds.Length != 0 || !string.IsNullOrEmpty(config.StateMachineProfileId))
                throw new InvalidOperationException("弹体配方包含未覆盖的玩法依赖。");
            return config;
        }

        /// <summary>
        /// 本地飞行配方的单目标及单次即时伤害依赖，不从快照外推敌方技能。
        /// </summary>
        internal sealed class FirstHitBinding
        {
            private readonly int _target, _version, _template, _effect;
            private readonly Fixed64 _damage;
            private readonly string _planRevision;

            internal FirstHitBinding(IWorldResolver services, int target, int version, int template)
            {
                _target = target;
                _version = version;
                _template = template;
                var plans = services.Resolve<TriggerPlanJsonDatabase>();
                if (target <= 0 || version <= 0 || !services.Resolve<MobaConfigDatabase>().TryGetProjectile(template, out var config) ||
                    config == null || plans.ContentRevision == null || !TryReadDamage(plans, config.OnHitEffectId, out _damage))
                    throw new InvalidOperationException("首次命中仅覆盖已核对的常量直接伤害计划。");
                _planRevision = plans.ContentRevision;
                _effect = config.OnHitEffectId;
                ReadConfig(services, template, config.CollisionLayerMask, this);
            }

            internal bool Matches(IWorldResolver services, ProjectileMO config) => config.Id == _template &&
                config.OnHitEffectId == _effect && services.Resolve<TriggerPlanJsonDatabase>().ContentRevision == _planRevision;

            internal ActorEntity ResolveTarget(IWorldResolver services, ActorEntity owner)
            {
                var registry = services.Resolve<MobaActorRegistry>();
                if (!registry.MatchesEntityVersion(_target, _version) || !registry.TryGet(_target, out var target) ||
                    ReferenceEquals(owner, target) || !target.hasTeam || !owner.hasTeam || target.team.Value == owner.team.Value ||
                    target.hasActorBrain || !target.hasResourceContainer || !target.hasCollisionId)
                    throw new InvalidOperationException("首次命中目标缺少匹配的角色生命周期或碰撞绑定。");
                return target;
            }

            internal Fixed64 ReadHealth(IWorldResolver services, ActorEntity owner) =>
                ResolveTarget(services, owner).resourceContainer.Value.Map[ResourceType.Hp].Current;

            internal bool CanAdvance(IWorldResolver services, ActorEntity owner, bool inFlight) =>
                ReadHealth(services, owner) > (inFlight ? _damage : Fixed64.Zero);

            private static bool TryReadDamage(TriggerPlanJsonDatabase plans, int effect, out Fixed64 damage)
            {
                damage = Fixed64.Zero;
                if (effect <= 0 || !plans.TryGetRecordByTriggerId(effect, out var record) ||
                    record.Plan.HasPredicate || (record.Plan.Cue != null && record.Plan.Cue is not NullTriggerCue) ||
                    !record.Plan.ExecutionControl.IsDefault || record.Plan.Schedule.Mode != EScheduleMode.Transient ||
                    record.Plan.Actions is not { Length: 1 }) return false;
                var action = record.Plan.Actions[0];
                if (!TryReadDamageAction(in action, out damage)) return false;
                return record.ExecutionRoot == null ||
                    record.ExecutionRoot is SequenceTriggerPlanExecutable { Children: { Count: 1 } children } &&
                    children[0] is ActionCallTriggerPlanExecutable node && TryReadDamageAction(node.Action, out var actual) && actual == damage;
            }

            private static bool TryReadDamageAction(in ActionCallPlan action, out Fixed64 damage)
            {
                damage = Fixed64.Zero;
                if (!action.Id.Equals(GiveDamageSchema.Instance.ActionId) || action.ScheduleMode != EActionScheduleMode.Immediate ||
                    action.Args is not { Count: 2 } args || !TryConstant(args, "damage_type", out var type) ||
                    type != (int)DamageType.True || !TryConstant(args, "damage_value", out var value) || value <= 0 || value > int.MaxValue)
                    return false;
                damage = MobaResourceFixedConvert.ToFixed((float)value);
                return damage > Fixed64.Zero;
            }

            private static bool TryConstant(Dictionary<string, ActionArgValue> args, string name, out double number)
            {
                number = 0;
                if (!args.TryGetValue(name, out var value) || value.Kind != ActionArgKind.NumericValue ||
                    value.Ref.Kind != ENumericValueRefKind.Const || value.Ref.HasMin || value.Ref.HasMax || value.Ref.HasScale) return false;
                number = value.Ref.ConstValue;
                return !double.IsNaN(number) && !double.IsInfinity(number);
            }
        }
    }
}

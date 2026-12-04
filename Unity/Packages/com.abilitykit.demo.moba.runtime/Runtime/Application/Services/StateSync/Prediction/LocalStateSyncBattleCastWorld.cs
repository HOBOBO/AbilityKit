using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.Collision;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.MotionSystem.Collision;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Runtime.Application.Services.Triggering;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Util.Converter;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Pipeline;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 已结算截面的槽位装载身份与绝对冷却，不携带活跃施法或资源事务。
    /// </summary>
    internal readonly struct LocalStateSyncCastSlot
    {
        internal readonly int Slot, SkillId, Level, DurationMs;
        internal readonly long EndMs;

        internal LocalStateSyncCastSlot(int slot, int skillId, int level, long endMs, int durationMs)
        {
            Slot = slot;
            SkillId = skillId;
            Level = level;
            EndMs = endMs;
            DurationMs = durationMs;
        }
    }

    /// <summary>
    /// 两槽离线经济观测；不能单独证明该刻没有在途施法或其他恢复依赖。
    /// </summary>
    internal readonly struct LocalStateSyncCastEconomy
    {
        internal readonly long ManaRaw;
        internal readonly LocalStateSyncCastSlot First, Second;

        internal LocalStateSyncCastEconomy(long manaRaw, LocalStateSyncCastSlot first, LocalStateSyncCastSlot second)
        {
            ManaRaw = manaRaw;
            First = first;
            Second = second;
        }
    }

    /// <summary>
    /// 离线供给方对同次权威提交的施法恢复覆盖声明。默认值表示未知，不等同于无在途施法。
    /// </summary>
    internal readonly struct LocalStateSyncBattleCastCoverage
    {
        private readonly LocalStateSyncCastStamp? _settledStamp;
        internal readonly LocalStateSyncWindupCut Windup;
        internal readonly LocalStateSyncBattleRosterCut Roster;

        private LocalStateSyncBattleCastCoverage(LocalStateSyncCastStamp? settledStamp, LocalStateSyncWindupCut windup,
            LocalStateSyncBattleRosterCut roster = null)
        {
            _settledStamp = settledStamp;
            Windup = windup;
            Roster = roster;
        }

        /// <summary>
        /// 离线供给方已确认同一刻没有在途施法，且配方排除了未来调度和其他未覆盖依赖。
        /// </summary>
        internal static LocalStateSyncBattleCastCoverage Settled(in LocalStateSyncCastStamp stamp) => new(stamp, null);

        internal static LocalStateSyncBattleCastCoverage InFlight(LocalStateSyncWindupCut windup) =>
            new(null, windup ?? throw new ArgumentNullException(nameof(windup)));

        /// <summary>
        /// 采用本地同刻名单截面，不与单角色恢复截面叠加。
        /// </summary>
        internal static LocalStateSyncBattleCastCoverage ForRoster(LocalStateSyncBattleRosterCut roster) =>
            new(null, null, roster ?? throw new ArgumentNullException(nameof(roster)));

        internal bool Matches(in LocalStateSyncCastStamp stamp) => Roster != null ? Roster.Matches(in stamp) : Windup != null
            ? Windup.Matches(in stamp)
            : _settledStamp is { } settledStamp && settledStamp.Matches(in stamp);

        internal (LocalStateSyncBattleCastCut Cut, bool Covered, bool RetainPrevious, bool InputFree) ResolveDelivery(
            in LocalStateSyncCastStamp stamp, in MobaActorStateImport actor, in LocalStateSyncCastEconomy economy,
            bool movementEnabled, int projectileMask,
            LocalStateSyncProjectileCut projectile, GatewayStateSyncActorSnapshot[] rows)
        {
            if (Roster is { } roster)
            {
                var covered = roster.Matches(in stamp) && roster.MatchesDelivery(rows, projectileMask) &&
                    (!movementEnabled || roster.SupportsLocalMovementInput) && projectile == null;
                return (new LocalStateSyncBattleCastCut(stamp.Tick, actor, economy,
                        projectile: covered ? roster.Flight : null, roster: covered ? roster : null),
                    covered, true, covered && roster.HasSettledReceipts);
            }

            var castCovered = Matches(in stamp);
            var windup = castCovered ? Windup : null;
            var projectileCovered = projectileMask == 0 ? projectile == null :
                projectile != null && windup == null && !movementEnabled && projectile.Matches(in stamp, projectileMask, rows);
            return (new LocalStateSyncBattleCastCut(stamp.Tick, actor, windup?.Economy ?? economy, windup,
                    projectileCovered ? projectile : null),
                castCovered && !movementEnabled && projectileCovered, false, false);
        }
    }

    /// <summary>
    /// 角色状态来自已提交快照，经济状态来自同一次提交的独立类型化截面。
    /// </summary>
    internal readonly struct LocalStateSyncBattleCastCut
    {
        internal readonly int Tick;
        internal readonly MobaActorStateImport Actor;
        internal readonly LocalStateSyncCastEconomy Economy;
        internal readonly LocalStateSyncWindupCut Windup;

        internal readonly LocalStateSyncProjectileCut Projectile;
        internal readonly LocalStateSyncBattleRosterCut Roster;

        internal LocalStateSyncBattleCastCut(int tick, MobaActorStateImport actor, LocalStateSyncCastEconomy economy,
            LocalStateSyncWindupCut windup = null,
            LocalStateSyncProjectileCut projectile = null, LocalStateSyncBattleRosterCut roster = null)
        {
            Tick = tick;
            Actor = actor;
            Economy = economy;
            Windup = windup;
            Projectile = projectile;
            Roster = roster;
        }

        internal LocalStateSyncBattleCastObservation Observe() => new LocalStateSyncBattleCastObservation(
            Tick, Economy, new Vec3(Actor.PosX, Actor.PosY, Actor.PosZ), Windup?.ElapsedMs,
            flight: Projectile?.Observation);

        internal LocalStateSyncBattleRecoveryPlan BuildRecoveryPlan(int projectileMask)
        {
            if (projectileMask == 0 ? Projectile != null : Projectile == null || Windup != null)
                throw new InvalidOperationException("候选缺少匹配的独立弹体截面。");
            if ((Roster != null && !ReferenceEquals(Roster.Flight, Projectile)) ||
                (Roster == null && Projectile?.IsRosterFlight == true))
                throw new InvalidOperationException("名单与弹体必须封存于同次组合截面。");
            var units = new List<ILocalStateSyncBattleRecoveryUnit>(4)
            {
                Roster is { } roster ? (ILocalStateSyncBattleRecoveryUnit)roster : new SingleActorBaseline(Economy),
            };
            if (Windup != null) units.Add(Windup);
            if (Projectile != null) units.Add(Projectile);
            return new LocalStateSyncBattleRecoveryPlan(units);
        }

        private sealed class SingleActorBaseline : ILocalStateSyncBattleRecoveryUnit
        {
            private readonly LocalStateSyncCastEconomy _economy;
            internal SingleActorBaseline(LocalStateSyncCastEconomy economy) => _economy = economy;

            public LocalStateSyncRecoveryState Owns => LocalStateSyncRecoveryState.ActorBaseline | LocalStateSyncRecoveryState.NarrowBaseline;
            public LocalStateSyncRecoveryState Requires => LocalStateSyncRecoveryState.None;
            public void Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target) => target.ValidateSingleActor(_economy);
            public void Import(LocalStateSyncBattleCastWorld.RecoveryContext target) => target.ImportSingleActor(_economy);
        }
    }

    /// <summary>
    /// 候选恢复的状态所有权。窄域基线是原有附加截面的依赖，不由名单基线提供。
    /// </summary>
    [Flags]
    internal enum LocalStateSyncRecoveryState { None = 0, ActorBaseline = 1, NarrowBaseline = 2, Windup = 4, Flight = 16 }

    /// <summary>
    /// 类型化恢复单元。预检不修改世界，导入复用状态所有者的恢复入口。
    /// </summary>
    internal interface ILocalStateSyncBattleRecoveryUnit
    {
        LocalStateSyncRecoveryState Owns { get; }
        LocalStateSyncRecoveryState Requires { get; }
        void Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target);
        void Import(LocalStateSyncBattleCastWorld.RecoveryContext target);
    }

    /// <summary>
    /// 在任何写入前核验唯一所有权、依赖和目标。失败的私有候选不进入追平。
    /// </summary>
    internal sealed class LocalStateSyncBattleRecoveryPlan
    {
        private readonly ILocalStateSyncBattleRecoveryUnit[] _units;

        internal LocalStateSyncBattleRecoveryPlan(IEnumerable<ILocalStateSyncBattleRecoveryUnit> units)
        {
            _units = units.ToArray();
            var provided = LocalStateSyncRecoveryState.None;
            foreach (var unit in _units)
            {
                if (unit == null || unit.Owns == LocalStateSyncRecoveryState.None || (provided & unit.Owns) != 0)
                    throw new InvalidOperationException("候选恢复计划包含空单元或重复状态所有者。");
                if ((provided & unit.Requires) != unit.Requires)
                    throw new InvalidOperationException("候选恢复计划缺少先行依赖。");
                provided |= unit.Owns;
            }
            if ((provided & LocalStateSyncRecoveryState.ActorBaseline) == 0)
                throw new InvalidOperationException("候选恢复计划缺少角色基线。");
        }

        internal void Restore(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            foreach (var unit in _units) unit.Preflight(target);
            foreach (var unit in _units) unit.Import(target);
        }
    }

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
            int? rosterCount, FirstHitBinding hit)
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
            if (services.Resolve<SkillCastCoordinator>().CaptureRunnerState(typed: true).Entries.Length != 0 ||
                _economy.Transactions.Length != 0 || _economy.Cooldowns.Length != 0 ||
                _economy.GlobalCooldowns.Length != 0 || _economy.KillRefunds.Length != 0 ||
                _links.Launchers.Length != 0 || _nextActorId <= stamp.Scope.ActorId ||
                _casts.Retains.Length != _links.Projectiles.Length || _casts.Runtimes.Length != _links.Projectiles.Length)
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
            int? rosterCount = null, FirstHitBinding hit = null)
        {
            var services = world.Services;
            var actors = services.Resolve<MobaActorRegistry>();
            if (services.Resolve<IFrameTime>().Frame.Value != stamp.Tick ||
                !actors.MatchesEntityVersion(stamp.Scope.ActorId, stamp.Scope.EntityVersion) ||
                !actors.TryGet(stamp.Scope.ActorId, out var owner))
                throw new InvalidOperationException("弹体截面不匹配权威 Tick 或角色生命周期。");
            if (hit != null && rosterCount != 2)
                throw new InvalidOperationException("首次命中截面需要固定的双角色名单。");
            return new LocalStateSyncProjectileCut(world, in stamp, mask, owner, rosterCount, hit);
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

        private void ValidateTarget(IWorldResolver services, ActorEntity owner)
        {
            ValidateCollisionBoundary(services, _mask, owner, Hit);
            if (services.Resolve<ActorIdAllocator>().NextId > _nextActorId || ResolveProjectile(services).ActiveCount != 0 ||
                ColliderOf(owner) != _ownerCollider || services.Resolve<MobaProjectileLinkService>().ActiveCount != 0)
                throw new InvalidOperationException("弹体候选不是空世界。");
            if (_flight.ActiveId.HasValue) ReadConfig(services, _flight.TemplateId, _mask, Hit);
        }

        internal void Restore(EntitasWorld world, ActorEntity owner)
        {
            var services = world.Services;
            var registry = services.Resolve<MobaActorRegistry>();
            var service = ResolveProjectile(services);
            var allocator = services.Resolve<ActorIdAllocator>();
            ValidateCollisionBoundary(services, _mask, owner, Hit);
            if (allocator.NextId > _nextActorId || service.ActiveCount != 0 || ColliderOf(owner) != _ownerCollider ||
                services.Resolve<MobaProjectileLinkService>().ActiveCount != 0)
                throw new InvalidOperationException("弹体候选不是空世界。");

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

    /// <summary>
    /// 同一已提交刻的离线前摇数据。配方负责排除外部事件、角色模式、Buff 和未来调度；
    /// 本截面不赋予任意战斗世界恢复资格。
    /// </summary>
    internal sealed class LocalStateSyncWindupCut : ILocalStateSyncBattleRecoveryUnit
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly SkillRunnerRollbackSnapshot _runner;
        private readonly MobaSkillCastRuntimeServiceSnapshot _runtime;
        private readonly MobaSkillEconomyServiceSnapshot _transactions;
        private readonly System.Collections.Generic.IReadOnlyList<MobaExecutionContextNode> _nodes;
        private readonly long _nextContextId;
        private readonly bool _firstSlotInitialized, _secondSlotInitialized;
        internal readonly LocalStateSyncCastEconomy Economy;
        internal readonly int ElapsedMs;

        private LocalStateSyncWindupCut(in LocalStateSyncCastStamp stamp, in LocalStateSyncCastEconomy economy,
            SkillRunnerRollbackSnapshot runner, in MobaSkillCastRuntimeServiceSnapshot runtime,
            in MobaSkillEconomyServiceSnapshot transactions, MobaExecutionContextRegistry contexts,
            bool firstSlotInitialized, bool secondSlotInitialized, int elapsedMs)
        {
            _stamp = stamp;
            Economy = economy;
            _runner = runner;
            _runtime = runtime;
            _transactions = transactions;
            _nodes = contexts.CaptureLifecycleSnapshot();
            _nextContextId = contexts.NextContextId;
            _firstSlotInitialized = firstSlotInitialized;
            _secondSlotInitialized = secondSlotInitialized;
            ElapsedMs = elapsedMs;
        }

        internal bool Matches(in LocalStateSyncCastStamp stamp) => _stamp.Matches(in stamp);

        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Owns => LocalStateSyncRecoveryState.Windup;
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Requires => LocalStateSyncRecoveryState.NarrowBaseline;

        void ILocalStateSyncBattleRecoveryUnit.Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            if (_stamp.Tick != target.Tick || !_stamp.Scope.Matches(in target.Scope))
                throw new InvalidOperationException("前摇截面与候选代际或 Tick 不匹配。");
        }

        void ILocalStateSyncBattleRecoveryUnit.Import(LocalStateSyncBattleCastWorld.RecoveryContext target) =>
            Restore(target.World, in target.Scope, target.Tick, target.Actor);

        /// <summary>
        /// 从隔离权威配方的已完成 Tick 捕获单一前摇，拒绝外部目标、派生对象和未覆盖的经济机制。
        /// </summary>
        internal static LocalStateSyncWindupCut Capture(EntitasWorld authority, in LocalStateSyncCastStamp stamp,
            int firstSlot, int secondSlot)
        {
            var services = authority.Services;
            var actors = services.Resolve<MobaActorRegistry>();
            var actorId = stamp.Scope.ActorId;
            if (services.Resolve<IFrameTime>().Frame.Value != stamp.Tick || actors.CopyActorIdsInOrder().Count != 1 ||
                !actors.MatchesEntityVersion(actorId, stamp.Scope.EntityVersion) || !actors.TryGet(actorId, out var actor))
                throw new InvalidOperationException("前摇截面不匹配权威 Tick 或角色生命周期。");

            var economy = new LocalStateSyncCastEconomy(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(firstSlot, out var firstSlotInitialized), ReadSlot(secondSlot, out var secondSlotInitialized));
            var cast = services.Resolve<SkillCastCoordinator>();
            var runner = cast.CaptureRunnerState(typed: true);
            var runtime = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            var transactions = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot();
            if (runner.Entries.Length != 1 || runtime.Runtimes.Length != 1 || runtime.Retains.Length != 0 ||
                transactions.Transactions.Length > 1 || transactions.Cooldowns.Length != 0 ||
                transactions.GlobalCooldowns.Length != 0 || transactions.KillRefunds.Length > transactions.Transactions.Length)
                throw new InvalidOperationException($"前摇截面存在未覆盖的战斗依赖：施法 {runner.Entries.Length}，" +
                    $"运行实例 {runtime.Runtimes.Length}，保留引用 {runtime.Retains.Length}，事务 {transactions.Transactions.Length}，" +
                    $"共享冷却 {transactions.Cooldowns.Length}，全局冷却 {transactions.GlobalCooldowns.Length}，退款 {transactions.KillRefunds.Length}。");

            var entry = runner.Entries[0];
            var running = runtime.Runtimes[0];
            var handle = new MobaSkillCastRuntimeHandle(entry.RuntimeId, entry.RuntimeGeneration, entry.RootContextId);
            if (entry.Stage != 0 || running.Stage != SkillCastStage.PreCast || running.PipelineEnded ||
                entry.ActorId != actorId || running.CasterActorId != actorId ||
                (entry.SkillSlot != firstSlot && entry.SkillSlot != secondSlot) ||
                (entry.Context.TargetActorId != 0 && entry.Context.TargetActorId != actorId) ||
                running.Children.Length != 0 || running.RuntimeId != entry.RuntimeId ||
                running.Generation != entry.RuntimeGeneration || running.RootContextId != entry.RootContextId ||
                entry.Context.CharacterModeOwnerId != 0 || entry.Context.HfsmParameterOwnerId != 0)
                throw new InvalidOperationException("前摇身份或恢复边界不匹配。");

            foreach (var transaction in transactions.Transactions)
                if (!transaction.Handle.Equals(handle) || transaction.ActorId != actorId ||
                    transaction.SkillId != entry.SkillId || transaction.SkillSlot != entry.SkillSlot ||
                    transaction.ResourceType != (int)ResourceType.Mana || transaction.ChargeCost != 0 ||
                    transaction.CooldownGroupId != 0 || transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0)
                    throw new InvalidOperationException("前摇事务超出单槽法力和冷却的恢复范围。");

            foreach (var refund in transactions.KillRefunds)
                if (!refund.Handle.Equals(handle) || refund.ActorId != actorId || refund.SkillId != entry.SkillId ||
                    refund.ResourceType != (int)ResourceType.Mana || refund.AmountRaw != transactions.Transactions[0].ResourceAmountRaw)
                    throw new InvalidOperationException("退款记录不属于同一个施法事务。");

            ValidatePipeline(cast.PrepareRunnerState(runner));
            if (!cast.TryGetLatestRunning(actorId, out var active))
                throw new InvalidOperationException("前摇截面未找到对应的施法进度。");
            return new LocalStateSyncWindupCut(in stamp, in economy, runner, in runtime, in transactions,
                services.Resolve<MobaExecutionContextRegistry>(), firstSlotInitialized, secondSlotInitialized, active.ElapsedMs);

            LocalStateSyncCastSlot ReadSlot(int slot, out bool initialized)
            {
                var loadout = SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slot);
                if (loadout == null || firstSlot == secondSlot)
                    throw new InvalidOperationException("前摇经济截面缺少有效的双槽装载。");
                if ((loadout.ChargesConfigured && (loadout.MaxCharges != 1 || loadout.CurrentCharges != 1 ||
                    loadout.ChargeRecoveryMs != 0 || loadout.NextChargeRecoveryTimeMs != 0)) ||
                    loadout.CooldownGroupId != 0 || loadout.IgnoreGlobalCooldown)
                    throw new InvalidOperationException("前摇经济截面不覆盖充能或共用冷却。");
                initialized = loadout.ChargesConfigured;
                return new LocalStateSyncCastSlot(slot, loadout.SkillId, loadout.Level,
                    loadout.CooldownEndTimeMs, loadout.CooldownDurationMs);
            }
        }

        internal void Restore(EntitasWorld candidate, in LocalStateSyncCastScope scope, int tick, ActorEntity actor)
        {
            if (_stamp.Tick != tick || !_stamp.Scope.Matches(in scope))
                throw new InvalidOperationException("前摇截面与候选代际或 Tick 不匹配。");

            var services = candidate.Services;
            var cast = services.Resolve<SkillCastCoordinator>();
            var prepared = cast.PrepareRunnerState(_runner);
            ValidatePipeline(prepared);
            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            contexts.RestoreLocalRegistry(_nodes, _nextContextId);
            services.Resolve<MobaSkillCastRuntimeService>().RestoreRollbackSnapshot(in _runtime);
            RestoreSlotInitialization(Economy.First.Slot, _firstSlotInitialized);
            RestoreSlotInitialization(Economy.Second.Slot, _secondSlotInitialized);
            services.Resolve<MobaSkillEconomyService>().RestoreRollbackSnapshot(in _transactions);
            cast.ImportPreparedRunnerRollbackState(prepared, localRollback: true);

            void RestoreSlotInitialization(int slot, bool initialized)
            {
                if (!initialized) return;
                var loadout = SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slot);
                loadout.ChargesConfigured = true;
                loadout.MaxCharges = loadout.CurrentCharges = 1;
                loadout.ChargeRecoveryMs = 0;
                loadout.NextChargeRecoveryTimeMs = 0;
            }
        }

        private static void ValidatePipeline(SkillCastCoordinator.PreparedRunnerRollback prepared)
        {
            var definition = prepared.Definitions[0];
            foreach (var phase in definition.PreCastPhases)
                if (!(phase is AbilityDelayPhase<SkillPipelineContext> || phase is SkillEconomyPhase || phase is SkillCommitPointPhase))
                    throw new InvalidOperationException("前摇配方包含未覆盖的阶段。");

            if (definition.CastPhases != null)
                foreach (var phase in definition.CastPhases)
                    if (!(phase is AbilityDelayPhase<SkillPipelineContext>))
                        throw new InvalidOperationException("前摇配方完成后不能进入未覆盖的战斗阶段。");
        }
    }

    /// <summary>
    /// 恢复本地运动管线及其在持续对象中的顺序；只接入已明确覆盖的周期对象。
    /// </summary>
    internal sealed partial class LocalStateSyncMotionRosterCut
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly ActorMotion[] _actors;
        private readonly MobaMotionContinuousRuntime.StateSyncMotion[] _sources;
        private readonly bool[] _liveHitCast;
        private readonly MobaTriggerIntervalContinuousService.RollbackEntry[] _intervals;
        private readonly (int Index, string Configuration)[] _intervalPositions;
        private readonly MobaBuffStateRecoveryProvider.TimedBuffCut _buffs;
        private readonly (int Index, int Target, int Buff, int Source, long Context)[] _buffPositions;
        private readonly (int Index, string Key, long Elapsed, long Interval)? _castPosition;
        private readonly bool[] _pausedByTags;
        private readonly int _nextSourceId;

        /// <summary>
        /// 跨名单首期只允许成员拥有自己的持续对象；涉及其他角色的对象仍由同名单恢复支持。
        /// </summary>
        internal bool HasCrossMemberDependencies => _sources.Any(source =>
                source.Identity.SourceActorId != source.Identity.OwnerActorId ||
                source.Identity.TargetActorId != source.Identity.OwnerActorId) ||
            _intervals.Any(interval => interval.SourceActorId != interval.TargetActorId) ||
            _buffPositions.Any(buff => buff.Source > 0 && buff.Source != buff.Target);

        private LocalStateSyncMotionRosterCut(in LocalStateSyncCastStamp stamp, ActorMotion[] actors,
            MobaMotionContinuousRuntime.StateSyncMotion[] sources, bool[] liveHitCast, int nextSourceId,
            MobaTriggerIntervalContinuousService.RollbackEntry[] intervals, (int, string)[] intervalPositions, bool[] pausedByTags,
            MobaBuffStateRecoveryProvider.TimedBuffCut buffs, (int, int, int, int, long)[] buffPositions,
            (int, string, long, long)? castPosition)
        {
            _stamp = stamp;
            _actors = actors;
            _sources = sources;
            _liveHitCast = liveHitCast;
            _intervals = intervals;
            _intervalPositions = intervalPositions;
            _buffs = buffs;
            _buffPositions = buffPositions;
            _castPosition = castPosition;
            _pausedByTags = pausedByTags;
            _nextSourceId = nextSourceId;
        }

        /// <summary>
        /// 绑定同刻角色运动，并在战斗名单截面中保留已覆盖周期对象的注册位置。
        /// </summary>
        internal static LocalStateSyncMotionRosterCut Capture(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            bool includeIntervals = false, bool includeTimedBuffs = false,
            IReadOnlyDictionary<long, MobaPassiveSkillLifecycleService.LocalPassiveBinding> passiveBindings = null,
            SkillRunnerRollbackEntry activeCast = null, int? flightActorId = null)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var ids = registry.CopyActorIdsInOrder().Where(id => id != flightActorId).ToArray();
            if (stamp.Revision <= 0 || stamp.Tick < 0 || services.Resolve<IFrameTime>().Frame.Value != stamp.Tick ||
                !registry.MatchesEntityVersion(stamp.Scope.ActorId, stamp.Scope.EntityVersion))
                throw new InvalidOperationException("活动运动截面不匹配已提交 Tick 或本地角色代际。");

            var continuous = services.Resolve<MobaContinuousManager>();
            var casts = services.Resolve<MobaSkillCastRuntimeService>();
            var instances = continuous.GetAllContinuous();
            var intervals = includeIntervals ? services.Resolve<MobaTriggerIntervalContinuousService>() : null;
            var intervalEntries = intervals?.CaptureRollbackEntries().ToArray() ??
                Array.Empty<MobaTriggerIntervalContinuousService.RollbackEntry>();
            var intervalPositions = new List<(int, string)>(intervalEntries.Length);
            var buffPositions = new List<(int, int, int, int, long)>();
            (int, string, long, long)? castPosition = null;
            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            var order = new Dictionary<IMotionSource, int>();
            var sources = new List<MobaMotionContinuousRuntime.StateSyncMotion>(instances.Count);
            var liveHitCast = new List<bool>(instances.Count);
            var pausedByTags = new bool[instances.Count];
            for (var index = 0; index < instances.Count; index++)
            {
                pausedByTags[index] = continuous.IsLocallyPausedByTags(instances[index]);
                if (includeTimedBuffs && instances[index] is BuffContinuousRuntime buff)
                {
                    buffPositions.Add((index, buff.TargetActorId, buff.BuffId, buff.SourceActorId, buff.SourceContextId));
                    continue;
                }
                if (instances[index] is MobaTriggerIntervalContinuousRuntime interval && intervals?.OwnsRuntime(interval) == true)
                {
                    if (!registry.Contains(interval.SourceActorId) || !registry.Contains(interval.TargetActorId) ||
                        interval.Process.RequireOutOfCombat ||
                        !contexts.TryGet(interval.SourceContextId, out var owner) || owner.IsEnded)
                        throw new InvalidOperationException($"周期对象 {interval.ProcessId} 的角色或 owner 依赖未覆盖。");
                    if (owner.Kind == MobaExecutionKind.PassiveActivation &&
                        (passiveBindings == null || !passiveBindings.TryGetValue(owner.ContextId, out var binding) ||
                         !binding.ProcessIds.Contains(interval.ProcessId) ||
                         interval.SourceActorId != owner.SourceActorId || interval.TargetActorId != owner.TargetActorId ||
                         !MatchesPassiveIntervalSource(interval, in owner, stamp.Tick)))
                        throw new InvalidOperationException($"周期对象 {interval.ProcessId} 不能唯一绑定到已提交的被动 owner。");
                    intervalPositions.Add((index, MobaContinuousLocalCheckpoint.Capture(interval).Configuration));
                    continue;
                }
                if (activeCast != null && !castPosition.HasValue && instances[index] is SkillPipelineContinuousRuntime pipelineRuntime &&
                    pipelineRuntime.CasterActorId == activeCast.ActorId && pipelineRuntime.SkillId == activeCast.SkillId &&
                    pipelineRuntime.SourceContextId == activeCast.SourceContextId &&
                    pipelineRuntime.ConfigId == activeCast.RunProgress.ConfigId && pipelineRuntime.IsActive &&
                    !pausedByTags[index] && pipelineRuntime.ModifierSourceId == 0)
                {
                    castPosition = (index, pipelineRuntime.Config.Id, pipelineRuntime.ElapsedRaw, pipelineRuntime.IntervalRemainingRaw);
                    continue;
                }
                if (instances[index] is not MobaMotionContinuousRuntime runtime ||
                    !registry.Contains(runtime.SourceActorId) || !registry.Contains(runtime.TargetActorId) ||
                    !order.TryAdd(runtime.LocalMotionSource, sources.Count))
                    throw new InvalidOperationException($"运动截面含有未覆盖的持续对象或角色关系：{instances[index].Config.Id}。");
                var motion = runtime.CaptureStateSyncMotion();
                sources.Add(motion);
                var handle = motion.Hit.SkillRuntimeHandle;
                liveHitCast.Add(handle.IsValid && casts.TryGet(in handle, out _));
            }
            if (intervalPositions.Count != intervalEntries.Length)
                throw new InvalidOperationException("周期对象的服务所有权与持续对象名单不一致。");
            if (activeCast != null && (!castPosition.HasValue || sources.Count == 0))
                throw new InvalidOperationException("在途截面缺少唯一的管线持续对象或活动运动。");
            var buffs = includeTimedBuffs ? services.Resolve<MobaBuffStateRecoveryProvider>().CaptureTimedBuffCut(
                services.Resolve<MobaPresentationCueSnapshotService>()) : null;

            var bound = new HashSet<int>();
            var locomotion = services.Resolve<MobaLocomotionRuntimeService>();
            var actors = new ActorMotion[ids.Length];
            for (var index = 0; index < actors.Length; index++)
            {
                var id = ids[index];
                if (!registry.TryGet(id, out var actor) || !actor.hasMotion || !actor.hasTransform || !actor.motion.Initialized ||
                    actor.motion.Pipeline?.Policy == null || actor.motion.Pipeline.Events != null || actor.motion.HitTriggerRuntime.IsValid ||
                    !services.Resolve<MobaMotionRuntimeDependencyService>().OwnsStandardSolver(actor.motion.Pipeline.Solver))
                    throw new InvalidOperationException($"角色 {id} 缺少可重建的正式运动依赖。");
                var pipeline = actor.motion.Pipeline;
                var version = registry.GetEntityVersion(id);
                locomotion.TryGetBinding(id, actor, version, pipeline, out var ownedLoco);
                var members = new List<int>();
                MotionSourceSnapshot? loco = null;
                foreach (var source in pipeline.CaptureSourceOrder())
                {
                    if (!source.IsActive) continue;
                    if (ownedLoco != null && ReferenceEquals(source, ownedLoco) && !loco.HasValue && ownedLoco.ExportSnapshot(out var state))
                    {
                        loco = state;
                        members.Add(-1);
                    }
                    else if (order.TryGetValue(source, out var member) && sources[member].Identity.OwnerActorId == id && bound.Add(member))
                        members.Add(member);
                    else
                        throw new InvalidOperationException($"角色 {id} 含有未覆盖的活动运动源。");
                }
                var output = actor.motion.Output;
                var collisionMember = -1;
                if (output.HasDominantCollisionPolicy && output.CollisionSource?.IsActive == true &&
                    !order.TryGetValue(output.CollisionSource, out collisionMember))
                    throw new InvalidOperationException($"角色 {id} 的碰撞策略来源不受支持。");
                output.CollisionSource = null;
                actors[index] = new ActorMotion(id, version, actor.transform.Value, actor.motion.State, output,
                    collisionMember, pipeline.Policy.CaptureState(), members.ToArray(), loco,
                    actor.hasMoveInput ? (actor.moveInput.Dx, actor.moveInput.Dz) : ((float, float)?)null);
            }
            if (bound.Count != sources.Count)
                throw new InvalidOperationException("运动来源未完整绑定角色名单。");
            return new LocalStateSyncMotionRosterCut(in stamp, actors, sources.ToArray(), liveHitCast.ToArray(),
                continuous.NextModifierSourceId, intervalEntries, intervalPositions.ToArray(), pausedByTags, buffs,
                buffPositions.ToArray(), castPosition);
        }

        /// <summary>
        /// 在未公开的候选中重绑正式求解器、运动源和管理器。调用方先恢复同刻角色、碰撞体与施法依赖；失败即丢弃候选。
        /// </summary>
        private static bool MatchesPassiveIntervalSource(MobaTriggerIntervalContinuousRuntime interval,
            in MobaExecutionContextNode owner, int tick)
        {
            var source = interval.SourceSnapshot;
            return source.ContextKind == EffectContextKind.ContinuousPeriodic && source.ConfigId == interval.ProcessId &&
                source.SourceActorId == owner.SourceActorId && source.TargetActorId == owner.TargetActorId &&
                source.SourceContextId == owner.ContextId && source.ParentContextId == owner.ContextId &&
                source.RootContextId == owner.ContextId && source.OwnerContextId == owner.ContextId &&
                source.Frame >= owner.CreatedFrame && source.Frame <= tick && !source.SkillRuntimeHandle.IsValid;
        }

        internal void Restore(IWorldResolver services, in LocalStateSyncCastStamp stamp)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var manager = services.Resolve<MobaContinuousManager>();
            var existing = manager.GetAllContinuous();
            var restoredCastPipeline = _castPosition.HasValue && existing.Count == 1
                ? existing[0] as SkillPipelineContinuousRuntime : null;
            if (!_stamp.Matches(in stamp) || services.Resolve<IFrameTime>().Frame.Value != stamp.Tick ||
                !registry.CopyActorIdsInOrder().SequenceEqual(_actors.Select(actor => actor.Id)) ||
                (_castPosition is { } expectedCast ? restoredCastPipeline == null || restoredCastPipeline.Config.Id != expectedCast.Key : existing.Count != 0))
                throw new InvalidOperationException("候选的提交、完整名单或运动管理器不匹配。");

            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            var casts = services.Resolve<MobaSkillCastRuntimeService>();
            for (var index = 0; index < _sources.Length; index++)
            {
                var source = _sources[index];
                if (source.Hit.IsValid && !contexts.TryGet(source.Hit.ExecutionScope.EffectContextId, out _))
                    throw new InvalidOperationException($"候选缺少碰撞回调上下文 {source.Hit.ExecutionScope.EffectContextId}。");
                var handle = source.Hit.SkillRuntimeHandle;
                if ((handle.IsValid && casts.TryGet(in handle, out _)) != _liveHitCast[index])
                    throw new InvalidOperationException("碰撞回调关联的施法活性与权威截面不一致。");
            }

            var solver = services.Resolve<MobaMotionRuntimeDependencyService>().ResolveDefaultSolver() ??
                throw new InvalidOperationException("候选缺少正式运动求解器。");
            var rebuilt = new IContinuous[_sources.Length];
            var locomotion = services.Resolve<MobaLocomotionRuntimeService>();
            foreach (var row in _actors)
            {
                if (!registry.TryGet(row.Id, out var actor) || !registry.MatchesEntityVersion(row.Id, row.Version) ||
                    !actor.hasMotion || !actor.hasTransform || !actor.transform.Value.Equals(row.Transform) ||
                    (actor.motion.Pipeline != null && actor.motion.Pipeline.CaptureSourceOrder().Any(source => source is not LocomotionMotionSource)))
                    throw new InvalidOperationException($"候选角色 {row.Id} 的生命周期、姿态或运动骨架不匹配。");
                var policy = new MotionPipelinePolicy();
                policy.RestoreState(in row.Policy);
                locomotion.Remove(row.Id);
                var previous = actor.motion.Pipeline;
                var pipeline = new MotionPipeline { Solver = solver, Policy = policy };
                var output = row.Output;
                actor.ReplaceMotion(pipeline, row.State, output, solver, policy, null, true, default);
                previous?.Dispose();
                if (row.Input is { } input) actor.ReplaceMoveInput(input.X, input.Z);
                else if (actor.hasMoveInput) actor.RemoveMoveInput();

                var members = new IMotionSource[row.Order.Length];
                for (var index = 0; index < members.Length; index++)
                {
                    var member = row.Order[index];
                    if (member < 0)
                    {
                        var state = row.Locomotion.Value;
                        var source = locomotion.Create(actor, row.Version, state.Float0);
                        source.ImportSnapshot(in state);
                        members[index] = source;
                    }
                    else
                    {
                        var runtime = _sources[member].Rebuild(registry, pipeline);
                        rebuilt[member] = runtime;
                        members[index] = runtime.LocalMotionSource;
                    }
                }
                pipeline.RestoreSourceMembership(members);
                if (row.CollisionMember >= 0)
                {
                    output.CollisionSource = ((MobaMotionContinuousRuntime)rebuilt[row.CollisionMember]).LocalMotionSource;
                    actor.ReplaceMotion(pipeline, row.State, output, solver, policy, null, true, default);
                }
            }
            if (_intervals.Length == 0 && _buffs == null && !_castPosition.HasValue)
            {
                manager.RestoreLocalRegistration(rebuilt);
                manager.RestoreLocalProjectionOwners(rebuilt, _nextSourceId);
                return;
            }

            var intervals = services.Resolve<MobaTriggerIntervalContinuousService>();
            var prepared = intervals.PrepareLocalRollback(_intervals);
            var ordered = new IContinuous[_pausedByTags.Length];
            if (_castPosition is { } castBinding)
            {
                restoredCastPipeline.RestoreLocalLifecycle(ContinuousState.Active, castBinding.Elapsed, castBinding.Interval);
                ordered[castBinding.Index] = restoredCastPipeline;
            }
            for (var index = 0; index < prepared.Count; index++)
            {
                var position = _intervalPositions[index];
                if (!string.Equals(position.Configuration, MobaContinuousLocalCheckpoint.Capture(prepared[index]).Configuration,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException($"周期对象 {prepared[index].ProcessId} 的配置与权威截面不一致。");
                ordered[position.Index] = prepared[index];
            }
            if (_buffs != null)
            {
                var buffs = _buffs.Restore(services.Resolve<MobaBuffStateRecoveryProvider>(), stamp.Tick,
                        _buffs.IncludesHud ? services.Resolve<MobaPresentationCueSnapshotService>() : null)
                    .ToDictionary(buff => (buff.TargetActorId, buff.BuffId, buff.SourceActorId, buff.SourceContextId));
                foreach (var binding in _buffPositions)
                {
                    if (!buffs.Remove((binding.Target, binding.Buff, binding.Source, binding.Context), out var buff))
                        throw new InvalidOperationException("候选计时 Buff 缺少注册身份。");
                    ordered[binding.Index] = buff;
                }
                if (buffs.Count != 0) throw new InvalidOperationException("候选计时 Buff 含有未绑定的注册项。");
            }
            var motionIndex = 0;
            var paused = new List<IContinuous>();
            for (var index = 0; index < ordered.Length; index++)
            {
                ordered[index] ??= rebuilt[motionIndex++];
                if (_pausedByTags[index]) paused.Add(ordered[index]);
            }
            var rebind = manager.PrepareLocalSubscriptionRebind(ordered);
            intervals.RestoreLocalIndex(prepared);
            manager.RestoreLocalRegistration(ordered);
            rebind();
            manager.RestoreLocalProjectionOwners(ordered, _nextSourceId);
            manager.ProjectLocalOwners(ordered);
            manager.RestoreLocalTagState(paused, registry.CopyActorIdsInOrder());
        }

        private sealed class ActorMotion
        {
            internal readonly int Id, Version, CollisionMember;
            internal readonly Transform3 Transform;
            internal readonly MotionState State;
            internal readonly MotionOutput Output;
            internal readonly MotionPipelinePolicyState Policy;
            internal readonly int[] Order;
            internal readonly MotionSourceSnapshot? Locomotion;
            internal readonly (float X, float Z)? Input;

            internal ActorMotion(int id, int version, Transform3 transform, MotionState state, MotionOutput output,
                int collisionMember, MotionPipelinePolicyState policy, int[] order, MotionSourceSnapshot? locomotion,
                (float X, float Z)? input)
            {
                Id = id;
                Version = version;
                Transform = transform;
                State = state;
                Output = output;
                CollisionMember = collisionMember;
                Policy = policy;
                Order = order;
                Locomotion = locomotion;
                Input = input;
            }
        }

        /// <summary>
        /// 快照导入已确认位置；用同次截面恢复平面快照没有携带的完整旋转和缩放。
        /// </summary>
        internal void RestoreExactPoses(MobaActorRegistry registry)
        {
            foreach (var row in _actors)
            {
                if (!registry.TryGet(row.Id, out var actor) || !registry.MatchesEntityVersion(row.Id, row.Version) ||
                    !actor.hasTransform || !actor.transform.Value.Position.Equals(row.Transform.Position))
                    throw new InvalidOperationException($"角色 {row.Id} 的快照姿态或生命周期不匹配。");
                actor.ReplaceTransform(row.Transform);
            }
        }
    }

    /// <summary>
    /// 本地同名单战斗基线：角色快照、法力与技能经济、施法上下文和运动属于同一提交。
    /// 配方必须排除未覆盖的战斗依赖和未来调度；不能把它当成任意战斗局面的完整快照。
    /// </summary>
    internal sealed partial class LocalStateSyncBattleRosterCut : ILocalStateSyncBattleRecoveryUnit
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly GatewayStateSyncActorSnapshot[] _rows;
        private readonly (int Version, long Hp, long Mana, LocalStateSyncCastSlot[] Slots, bool[] Initialized)[] _economies;
        private readonly LocalStateSyncMotionRosterCut _motion;
        private readonly MobaPassiveSkillLifecycleService.LocalPassiveBinding[][] _passives;
        private readonly IReadOnlyList<MobaExecutionContextNode> _contexts;
        private readonly long _nextContext;
        private readonly MobaSkillCastRuntimeServiceSnapshot _casts;
        private readonly MobaSkillEconomyServiceSnapshot _economy;
        private readonly int _nextActor;
        private readonly SkillRunnerRollbackSnapshot _activeRunner;
        private readonly MobaAreaRuntimeRollbackCheckpoint _areaMetadata;
        private readonly ProjectileService.LocalAreaCut _areaPhysics;
        private readonly int[] _colliderActorOrder;
        private readonly MobaPlayerLoadout[] _assembly;
        private readonly long _configRevision;
        internal LocalStateSyncProjectileCut Flight { get; }
        internal int RoleCount => _rows.Length;

        private LocalStateSyncBattleRosterCut(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            IReadOnlyList<GatewayStateSyncActorSnapshot> rows, bool includeReleasedMotion,
            IReadOnlyDictionary<int, MobaPlayerLoadout> assembly = null, LocalStateSyncProjectileCut flight = null)
        {
            _stamp = stamp;
            Flight = flight;
            _rows = rows.OrderBy(row => row.ActorId).ToArray();
            var registry = services.Resolve<MobaActorRegistry>();
            if (!registry.CopyActorIdsInOrder().Where(id => id != Flight?.ActorId).SequenceEqual(_rows.Select(row => row.ActorId)))
                throw new InvalidOperationException("权威快照没有提供同次提交的完整角色名单。");

            var passives = services.Resolve<MobaPassiveSkillLifecycleService>();
            _passives = new MobaPassiveSkillLifecycleService.LocalPassiveBinding[_rows.Length][];
            var passiveOwners = new Dictionary<long, MobaPassiveSkillLifecycleService.LocalPassiveBinding>();
            for (var index = 0; index < _rows.Length; index++)
            {
                if (!registry.TryGet(_rows[index].ActorId, out var actor) || !actor.hasSkillLoadout)
                    throw new InvalidOperationException("名单截面缺少技能装配。");
                _passives[index] = passives.CaptureLocalBindings(actor, stamp.Tick);
                if (Flight?.Hit != null && _passives[index].Any(binding => binding.TriggerIds.Length != 0))
                    throw new InvalidOperationException("首次命中截面不覆盖活动被动。");
                foreach (var binding in _passives[index])
                    if (!passiveOwners.TryAdd(binding.Owner, binding))
                        throw new InvalidOperationException($"名单被动 owner {binding.Owner} 重复。");
            }
            ValidatePassiveSubscriptions(services);
            var coordinator = services.Resolve<SkillCastCoordinator>();
            var runner = coordinator.CaptureRunnerState(typed: true);
            _economy = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot();
            var links = services.Resolve<MobaProjectileLinkService>().CaptureRollbackState();
            if ((!includeReleasedMotion && runner.Entries.Length != 0) || _economy.Cooldowns.Length != 0 ||
                _economy.GlobalCooldowns.Length != 0 || (Flight == null && links.Projectiles.Length != 0) || links.Launchers.Length != 0)
                throw new InvalidOperationException($"名单截面 Tick {stamp.Tick} 不覆盖当前运行状态：" +
                    $"施法管线={runner.Entries.Length}，经济事务={_economy.Transactions.Length}，" +
                    $"组冷却={_economy.Cooldowns.Length}，全局冷却={_economy.GlobalCooldowns.Length}，" +
                    $"击杀返还凭证={_economy.KillRefunds.Length}，弹体={links.Projectiles.Length}，发射器={links.Launchers.Length}。");
            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            _contexts = contexts.CaptureLifecycleSnapshot();
            if (_contexts.Any(node => !node.IsEnded && node.Kind == MobaExecutionKind.PassiveActivation &&
                    !passiveOwners.ContainsKey(node.ContextId)))
                throw new InvalidOperationException("名单截面含有未绑定的存活被动根。");
            _nextContext = contexts.NextContextId;
            _casts = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            var activeCast = includeReleasedMotion ? ValidateReleasedMotion(coordinator, runner, stamp.Scope.ActorId) : null;
            _activeRunner = activeCast == null ? null : runner;
            _motion = LocalStateSyncMotionRosterCut.Capture(services, in stamp, includeIntervals: true,
                includeTimedBuffs: true, passiveBindings: passiveOwners, activeCast: activeCast, flightActorId: Flight?.ActorId);
            _nextActor = services.Resolve<ActorIdAllocator>().NextId;
            foreach (var transaction in _economy.Transactions)
            {
                if (activeCast != null) continue;
                if (transaction.State != MobaSkillEconomyTransactionState.Committed || transaction.ResourceAmountRaw < 0 ||
                    transaction.ResourceType != (int)ResourceType.Mana || transaction.CooldownGroupId != 0 ||
                    transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0 ||
                    !registry.Contains(transaction.ActorId) ||
                    !_casts.Runtimes.Any(cast => cast.RuntimeId == transaction.Handle.RuntimeId &&
                        cast.Generation == transaction.Handle.Generation && cast.RootContextId == transaction.Handle.RootContextId &&
                        cast.PipelineEnded && !cast.IsEnding && !cast.IsEnded && cast.CasterActorId == transaction.ActorId &&
                        cast.SkillId == transaction.SkillId && cast.SkillSlot == transaction.SkillSlot) ||
                    !_casts.Retains.Any(retain => retain.Runtime.Equals(transaction.Handle) &&
                        retain.Runtime.RootContextId == transaction.Handle.RootContextId && retain.Child.Kind == MobaSkillRuntimeChildKind.Buff))
                    throw new InvalidOperationException("名单截面只恢复已收招、仍由计时 Buff 保留的已提交经济事务。");
            }
            if (_casts.Retains.Any(retain => retain.Child.Kind != MobaSkillRuntimeChildKind.Area &&
                    retain.Child.Kind != MobaSkillRuntimeChildKind.Buff &&
                    (Flight?.ActorId == null || retain.Child.Kind != MobaSkillRuntimeChildKind.Projectile)))
                throw new InvalidOperationException("名单截面不覆盖外部施法保留引用。");
            _areaMetadata = services.Resolve<MobaAreaRuntimeService>().CaptureCandidateState(in _casts);
            var actorByCollider = GetColliders(registry).Where(pair => pair.Key != Flight?.ActorId)
                .ToDictionary(pair => pair.Value, pair => pair.Key);
            _colliderActorOrder = actorByCollider.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToArray();
            if (Flight != null && _areaMetadata.Areas.Length != 0)
                throw new InvalidOperationException("固定名单弹体组合不覆盖区域。");
            if (Flight == null) _areaPhysics = ((ProjectileService)services.Resolve<IProjectileService>()).CaptureLocalAreaCut(new FrameIndex(stamp.Tick),
                _areaMetadata.Areas.ToDictionary(area => area.AreaId, area => (area.OwnerActorId, area.CollisionLayerMask,
                    area.RootContextId, area.ClaimTargetsWithinGroup ? (int?)area.GroupKey : null)), actorByCollider, registry.Contains);

            _economies = new (int, long, long, LocalStateSyncCastSlot[], bool[])[_rows.Length];
            for (var index = 0; index < _rows.Length; index++)
            {
                var row = _rows[index];
                if (row.Kind != 1 || !registry.TryGet(row.ActorId, out var actor) || !actor.hasTeam ||
                    (int)actor.team.Value != row.TeamId || !actor.transform.Value.Position.Equals(new Vec3(row.X, row.Y, row.Z)) ||
                    !actor.hasSkillLoadout || !actor.hasResourceContainer)
                    throw new InvalidOperationException($"快照角色 {row.ActorId} 不匹配已提交的战斗状态。");
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                if (row.Hp != hp.Current.ToSingle() || row.HpMax != hp.LastMax.ToSingle())
                    throw new InvalidOperationException($"快照血量与角色 {row.ActorId} 的已提交状态不符。");
                var slots = actor.skillLoadout.ActiveSkills;
                var states = new LocalStateSyncCastSlot[slots.Length];
                var initialized = new bool[slots.Length];
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    var slot = slots[slotIndex];
                    if (slot.IgnoreGlobalCooldown || slot.CooldownGroupId != 0 || (slot.ChargesConfigured &&
                        (slot.MaxCharges != 1 || slot.CurrentCharges != 1 || slot.ChargeRecoveryMs != 0 || slot.NextChargeRecoveryTimeMs != 0)))
                        throw new InvalidOperationException("名单截面不覆盖充能或共用冷却。");
                    states[slotIndex] = new LocalStateSyncCastSlot(slot.ResolveSlot(slotIndex), slot.SkillId, slot.Level,
                        slot.CooldownEndTimeMs, slot.CooldownDurationMs);
                    initialized[slotIndex] = slot.ChargesConfigured;
                }
                _economies[index] = (registry.GetEntityVersion(row.ActorId), hp.Current.RawValue,
                    actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue, states, initialized);
            }
            ValidateSettledReceipts(registry);

            if (assembly != null)
            {
                if (assembly.Count != _rows.Length || _nextActor <= _rows[^1].ActorId || _areaMetadata.Areas.Length != 0 ||
                    _activeRunner != null || _colliderActorOrder.Length != _rows.Length || _motion.HasCrossMemberDependencies ||
                    _contexts.Any(node => !node.IsEnded && (node.SourceActorId > 0 && !registry.Contains(node.SourceActorId) ||
                        node.TargetActorId > 0 && node.TargetActorId != node.SourceActorId)))
                    throw new InvalidOperationException("跨名单截面不覆盖活动区域、在途施法和跨成员持续依赖。");
                _configRevision = services.Resolve<MobaConfigDatabase>().Version;
                _assembly = new MobaPlayerLoadout[_rows.Length];
                var owners = new HashSet<string>();
                var networkOwners = new HashSet<int>();
                for (var index = 0; index < _rows.Length; index++)
                {
                    var row = _rows[index];
                    if (!assembly.TryGetValue(row.ActorId, out var loadout) || !registry.TryGet(row.ActorId, out var member) ||
                        _economies[index].Version != 1 || !member.hasOwnerPlayerId ||
                        !member.ownerPlayerId.Value.Equals(loadout.PlayerId) || !member.hasChampionLevel ||
                        member.championLevel.Value != loadout.Level || member.skillLoadout.HeroId != loadout.HeroId ||
                        row.Code != loadout.HeroId || row.TeamId != loadout.TeamId || row.OwnerNetId <= 0 ||
                        string.IsNullOrEmpty(loadout.PlayerId.Value) || !owners.Add(loadout.PlayerId.Value) ||
                        !networkOwners.Add(row.OwnerNetId) || loadout.MainType != (int)EntityMainType.Unit ||
                        loadout.UnitSubType != (int)UnitSubType.Hero || member.hasActorBrain || member.hasOwnerLink ||
                        member.hasSummonMeta || member.hasLifetime || member.hasActorDespawnRequest ||
                        (loadout.BrainId > 0 && loadout.EnableBrainOnSpawn))
                        throw new InvalidOperationException($"角色 {row.ActorId} 不符合首次生命周期、归属或正式装载约束。");
                    _assembly[index] = new MobaPlayerLoadout(loadout.PlayerId, loadout.TeamId, loadout.HeroId,
                        loadout.AttributeTemplateId, loadout.Level, loadout.BasicAttackSkillId, loadout.SkillIds?.ToArray(),
                        loadout.SpawnIndex, loadout.UnitSubType, loadout.MainType, loadout.HasSpawnPosition,
                        loadout.SpawnX, loadout.SpawnY, loadout.SpawnZ, loadout.BrainId, loadout.EnableBrainOnSpawn);
                }
            }
        }

        internal bool HasSettledReceipts => _economy.KillRefunds.Length != 0;

        /// <summary>
        /// 已恢复正式运动骨架的普通名单可以继续消费本地移动；在途弹体和结算凭证保留各自的追帧约束。
        /// </summary>
        internal bool SupportsLocalMovementInput => Flight == null && !HasSettledReceipts && _activeRunner == null;

        internal bool HasAssembly => _assembly != null;

        /// <summary>
        /// 从同一权威世界封存整份名单及正式装载，不接受跨 Tick 补齐的角色描述。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut CaptureAssembly(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            IReadOnlyList<GatewayStateSyncActorSnapshot> rows, IReadOnlyDictionary<int, MobaPlayerLoadout> assembly) =>
            new(services, in stamp, rows, false, assembly ?? throw new ArgumentNullException(nameof(assembly)));

        /// <summary>
        /// 仅用于已经初始化系统、但未走正式开局发布的私有空世界。
        /// </summary>
        internal void Assemble(IWorldResolver services)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var initializer = services.Resolve<ActorEntityInitPipeline>();
            var allocator = services.Resolve<ActorIdAllocator>();
            if (!HasAssembly || registry.CopyActorIdsInOrder().Count != 0 || allocator.NextId != 1 ||
                services.Resolve<IFrameTime>().Frame.Value != 0 || services.Resolve<MobaConfigDatabase>().Version != _configRevision ||
                !initializer.Initializers.Steps.Select(step => step.Id).SequenceEqual(
                    new[] { "core.model", "core.attributes", "core.skills", "core.brain" }))
                throw new InvalidOperationException("名单恢复需要同配置修订、无扩展初始化器的私有空世界。");

            var requests = new MobaActorSpawnRequest[_rows.Length];
            for (var index = 0; index < requests.Length; index++)
            {
                var actorId = _colliderActorOrder[index];
                var loadout = _assembly[Array.FindIndex(_rows, row => row.ActorId == actorId)];
                var spec = MobaConverter.ToActorBuildSpec(actorId, in loadout);
                var request = MobaActorSpawnRequest.FromSpec(in spec);
                request.Initializer = (entity, _) =>
                {
                    if (!initializer.TryInitializeFromLoadout(entity, in loadout, out var error))
                        throw new InvalidOperationException(error);
                };
                requests[index] = request;
            }
            if (!services.Resolve<IMobaActorSpawnCoordinator>().TryPrepareBatch(requests, out var batch) || !batch.Success ||
                !MatchesRoster(registry) || !GetColliders(registry).OrderBy(pair => pair.Value).Select(pair => pair.Key)
                    .SequenceEqual(_colliderActorOrder))
                throw new InvalidOperationException("私有候选的角色生成、注册或碰撞顺序不匹配。");

            var players = services.Resolve<MobaPlayerActorMapService>();
            for (var index = 0; index < _rows.Length; index++)
                players.Bind(_assembly[index].PlayerId, _rows[index].ActorId);
        }

        /// <summary>
        /// 对比逻辑身份，不把位姿和资源变化误判成名单变化。
        /// </summary>
        internal bool MatchesMembership(IReadOnlyList<GatewayStateSyncActorSnapshot> rows) => rows != null &&
            _rows.Length == rows.Count && _rows.Zip(rows.OrderBy(row => row.ActorId), SameMember).All(match => match);

        internal static bool SameMember(GatewayStateSyncActorSnapshot left, GatewayStateSyncActorSnapshot right) =>
            left.ActorId == right.ActorId && left.Kind == right.Kind && left.Code == right.Code && left.OwnerNetId == right.OwnerNetId;

        /// <summary>
        /// 边界只允许远端一进一退；保留角色及装载配置修订不变。
        /// </summary>
        internal bool AllowsReplacement(LocalStateSyncBattleRosterCut target, int localActorId, HashSet<int> retiredIds)
        {
            if (target == null || !target.HasAssembly || _rows.Length != target._rows.Length ||
                target._nextActor < _nextActor || (HasAssembly && _configRevision != target._configRevision)) return false;
            var kept = 0;
            var added = 0;
            for (var index = 0; index < target._rows.Length; index++)
            {
                var row = target._rows[index];
                var previous = Array.FindIndex(_rows, member => member.ActorId == row.ActorId);
                if (retiredIds.Contains(row.ActorId)) return false;
                if (previous < 0)
                {
                    if (row.ActorId == localActorId || row.ActorId < _nextActor || ++added > 1) return false;
                }
                else
                {
                    if (!SameMember(_rows[previous], row) || _economies[previous].Version != target._economies[index].Version ||
                        (HasAssembly && !_assembly[previous].PlayerId.Equals(target._assembly[index].PlayerId))) return false;
                    kept++;
                }
            }
            return (kept == _rows.Length - 1 && added == 1 || kept == _rows.Length) &&
                target._rows.Any(row => row.ActorId == localActorId);
        }

        /// <summary>
        /// 单角色空场只接入已经扣费、没有待执行效果的在途施法；其他阶段保持拒绝。
        /// </summary>
        private SkillRunnerRollbackEntry ValidateReleasedMotion(SkillCastCoordinator coordinator,
            SkillRunnerRollbackSnapshot runner, int actorId)
        {
            if (_rows.Length != 1 || runner.Entries.Length != 1 || _casts.Runtimes.Length != 1 ||
                _economy.Transactions.Length != 1 || _casts.Retains.Any(retain => retain.Child.Kind != MobaSkillRuntimeChildKind.Buff))
                throw new InvalidOperationException("在途运动只支持单角色、单施法、单笔已提交事务。");
            var entry = runner.Entries[0];
            var running = _casts.Runtimes[0];
            var transaction = _economy.Transactions[0];
            if (entry.ActorId != actorId || entry.Context.TargetActorId != 0 ||
                running.CasterActorId != actorId || running.RuntimeId != entry.RuntimeId || running.Generation != entry.RuntimeGeneration ||
                running.RootContextId != entry.RootContextId || running.SkillId != entry.SkillId || running.SkillSlot != entry.SkillSlot ||
                running.PipelineEnded || running.IsEnding || running.IsEnded ||
                running.Children.Any(child => child.Kind != MobaSkillRuntimeChildKind.Buff) ||
                transaction.ActorId != actorId || transaction.SkillId != entry.SkillId || transaction.SkillSlot != entry.SkillSlot ||
                transaction.Handle.RuntimeId != entry.RuntimeId || transaction.Handle.Generation != entry.RuntimeGeneration ||
                transaction.Handle.RootContextId != entry.RootContextId || transaction.State != MobaSkillEconomyTransactionState.Committed ||
                transaction.ResourceType != (int)ResourceType.Mana || transaction.ResourceAmountRaw < 0 || transaction.ChargeCost != 0 ||
                transaction.CooldownGroupId != 0 || transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0)
                throw new InvalidOperationException("在途运动的施法身份或已提交法力事务不受支持。");
            var phases = coordinator.PrepareRunnerState(runner).Definitions[0].CastPhases;
            var progress = entry.RunProgress;
            if (!progress.HasCurrentPhase || progress.IsPaused || progress.IsCancelled)
                throw new InvalidOperationException("在途运动缺少可继续推进的阶段。");
            for (var index = progress.CurrentPhaseIndex; index < phases.Count; index++)
                if (phases[index] is not AbilityDelayPhase<SkillPipelineContext> &&
                    !(index == progress.CurrentPhaseIndex && phases[index] is SkillTimelinePhase timeline &&
                      timeline.HasCompletedEffectSchedule(progress.Phases[index])))
                    throw new InvalidOperationException($"在途运动仍有未覆盖的阶段：{phases[index].GetType().Name}。");
            return entry;
        }

        /// <summary>
        /// 只允许名单已封存法力、且不依赖字典遍历顺序的结算凭证；无需原施法仍然存活。
        /// </summary>
        private void ValidateSettledReceipts(MobaActorRegistry registry)
        {
            if (!HasSettledReceipts) return;
            var owners = new HashSet<int>();
            var runtimes = new HashSet<long>();
            foreach (var receipt in _economy.KillRefunds)
            {
                var handle = receipt.Handle;
                if (!owners.Add(receipt.ActorId) || !runtimes.Add(handle.RuntimeId) ||
                    handle.RuntimeId <= 0 || handle.RuntimeId >= _casts.NextRuntimeId ||
                    handle.Generation <= 0 || handle.Generation >= _casts.NextGeneration ||
                    handle.RootContextId <= 0 || handle.RootContextId >= _nextContext ||
                    receipt.SkillId <= 0 || receipt.AmountRaw <= 0 || receipt.ResourceType != (int)ResourceType.Mana ||
                    !registry.TryGet(receipt.ActorId, out var actor) || !actor.hasSkillLoadout ||
                    !actor.skillLoadout.ActiveSkills.Any(slot => slot.SkillId == receipt.SkillId) ||
                    !MobaResourceMutation.TryGetState(actor, ResourceType.Mana, out _))
                    throw new InvalidOperationException($"名单截面 Tick {_stamp.Tick} 的击杀返还凭证身份、技能、资源或唯一性校验失败。");
                foreach (var cast in _casts.Runtimes)
                    if (cast.RuntimeId == handle.RuntimeId && (cast.Generation != handle.Generation ||
                        cast.RootContextId != handle.RootContextId || cast.CasterActorId != receipt.ActorId || cast.SkillId != receipt.SkillId))
                        throw new InvalidOperationException($"名单截面 Tick {_stamp.Tick} 的击杀返还凭证与存活施法身份不符。");
            }
        }

        /// <summary>
        /// 私有候选的普通追平 Tick 不得启动施法或改变已结算凭证。
        /// </summary>
        internal void ValidateSettledReceiptReplay(IWorldResolver services)
        {
            var casts = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            var actual = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot().KillRefunds;
            if (casts.NextRuntimeId != _casts.NextRuntimeId || actual.Length != _economy.KillRefunds.Length)
                throw new InvalidOperationException("结算凭证候选的追平区间启动了施法或改变了凭证。");
            for (var index = 0; index < actual.Length; index++)
            {
                var receipt = actual[index];
                var expected = _economy.KillRefunds[index];
                if (!receipt.Handle.Equals(expected.Handle) || receipt.Handle.RootContextId != expected.Handle.RootContextId ||
                    receipt.ActorId != expected.ActorId || receipt.SkillId != expected.SkillId ||
                    receipt.ResourceType != expected.ResourceType || receipt.AmountRaw != expected.AmountRaw)
                    throw new InvalidOperationException("结算凭证候选的追平区间改变了凭证原值。");
            }
        }

        /// <summary>
        /// 在权威 Tick 封存类型化本地截面；禁止跨提交拼装名单与运行状态。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut Capture(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            IReadOnlyList<GatewayStateSyncActorSnapshot> rows, bool includeReleasedMotion = false) =>
            new(services, in stamp, rows, includeReleasedMotion);

        /// <summary>
        /// 同一提交封存固定名单与零／单枚隔离弹体；不允许另补弹体、换员描述或在途施法管线。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut CaptureWithFlight(EntitasWorld world, in LocalStateSyncCastStamp stamp,
            GatewayStateSyncActorSnapshot[] rows, int mask, LocalStateSyncProjectileCut.FirstHitBinding hit = null,
            bool networkProjection = false)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            var roleRows = rows.Where(row => row.Kind != (int)SpawnEntityKind.Projectile).ToArray();
            if (roleRows.Length == 0) throw new InvalidOperationException("弹体组合缺少角色基线。");
            var flight = LocalStateSyncProjectileCut.Capture(world, in stamp, mask, roleRows.Length, hit);
            if (networkProjection) rows = flight.NormalizeNetworkProjection(rows);
            if (!flight.Matches(in stamp, mask, rows))
                throw new InvalidOperationException("权威快照未完整提供已提交的弹体名单。");
            return new LocalStateSyncBattleRosterCut(world.Services, in stamp, roleRows, false, flight: flight);
        }

        internal bool Matches(in LocalStateSyncCastStamp stamp) => _stamp.Matches(in stamp);

        internal bool MatchesDelivery(GatewayStateSyncActorSnapshot[] rows, int mask) => Flight == null
            ? mask == 0 && MatchesRows(rows)
            : rows != null && Flight.Matches(in _stamp, mask, rows) &&
                MatchesRows(rows.Where(row => row.ActorId != Flight.ActorId).ToArray());

        internal bool MatchesRows(IReadOnlyList<GatewayStateSyncActorSnapshot> rows) => rows != null &&
            rows.Count == _rows.Length && rows.OrderBy(row => row.ActorId).SequenceEqual(_rows);

        internal bool MatchesRoster(MobaActorRegistry registry, int? flightActorId = null)
        {
            var index = 0;
            foreach (var id in registry.CopyActorIdsInOrder())
            {
                if (id == flightActorId) continue;
                if (index >= _rows.Length || id != _rows[index].ActorId || !registry.MatchesEntityVersion(id, _economies[index].Version))
                    return false;
                index++;
            }
            return index == _rows.Length;
        }

        /// <summary>
        /// 在已对齐权威 Tick 的私有世界，先导入角色和碰撞，再恢复上下文和运动来源。
        /// </summary>
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Owns => LocalStateSyncRecoveryState.ActorBaseline;
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Requires => LocalStateSyncRecoveryState.None;

        void ILocalStateSyncBattleRecoveryUnit.Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target) =>
            ValidateTarget(target.World.Services, in target.Scope, target.Tick);

        void ILocalStateSyncBattleRecoveryUnit.Import(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            target.AlignClock();
            RestoreValidated(target.World.Services, target.Tick);
            target.ValidateRosterSlots();
        }

        private void ValidateTarget(IWorldResolver services, in LocalStateSyncCastScope scope, int tick)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var allocator = services.Resolve<ActorIdAllocator>();
            if (tick != _stamp.Tick || !_stamp.Scope.Matches(in scope) || !MatchesRoster(registry) || allocator.NextId > _nextActor)
                throw new InvalidOperationException("候选名单、角色生命周期或提交范围不匹配。");
            ValidateSettledReceipts(registry);
        }

        internal void Restore(IWorldResolver services, in LocalStateSyncCastScope scope, int tick)
        {
            ValidateTarget(services, in scope, tick);
            RestoreValidated(services, tick);
        }

        private void RestoreValidated(IWorldResolver services, int tick)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var allocator = services.Resolve<ActorIdAllocator>();
            var states = _rows.Select(row => new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z,
                row.Rotation, row.Hp, row.HpMax, row.TeamId, row.Kind, row.Code, row.OwnerNetId)).ToArray();
            var importer = new MobaLogicWorldStateImporter(registry, null, null);
            var result = importer.ImportScopedFullSnapshot(states, tick, registry.CopyActorIdsInOrder());
            if (result.Updated != _rows.Length || result.Failed != 0)
                throw new InvalidOperationException("候选角色快照导入失败。");
            _motion.RestoreExactPoses(registry);

            var spawn = services.Resolve<MobaActorSpawnService>();
            for (var index = 0; index < _rows.Length; index++)
            {
                registry.TryGet(_rows[index].ActorId, out var actor);
                var state = _economies[index];
                var slots = actor.skillLoadout.ActiveSkills;
                var mana = actor.resourceContainer.Value.Map[ResourceType.Mana];
                if (slots.Length != state.Slots.Length || state.Mana < 0 || state.Mana > mana.LastMax.RawValue)
                    throw new InvalidOperationException("候选角色的经济装配与权威截面不符。");
                mana.Current = Fixed64.FromRaw(state.Mana);
                actor.resourceContainer.Value.Map[ResourceType.Hp].Current = Fixed64.FromRaw(state.Hp);
                MobaResourceAttributeContextProjector.RefreshRestored(actor);
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    var slot = slots[slotIndex];
                    var restored = state.Slots[slotIndex];
                    if (slot.ResolveSlot(slotIndex) != restored.Slot || slot.SkillId != restored.SkillId || slot.Level != restored.Level || slot.ChargesConfigured ||
                        slot.CooldownGroupId != 0 || slot.IgnoreGlobalCooldown)
                        throw new InvalidOperationException("候选技能装载与权威截面不符。");
                    slot.CooldownEndTimeMs = restored.EndMs;
                    slot.CooldownDurationMs = restored.DurationMs;
                    slot.ChargesConfigured = state.Initialized[slotIndex];
                    if (slot.ChargesConfigured) slot.MaxCharges = slot.CurrentCharges = 1;
                }
                if (actor.hasCollisionId)
                {
                    var collision = services.Resolve<ICollisionService>().World;
                    collision.Update(actor.collisionId.Value, actor.transform.Value, actor.collider.LocalShape);
                }
                else if (actor.hasCollider && !spawn.TryRegisterCollision(actor))
                    throw new InvalidOperationException("候选碰撞体未能绑定到已导入角色。");
            }
            services.Resolve<MobaExecutionContextRegistry>().RestoreLocalRegistry(_contexts, _nextContext);
            var passives = services.Resolve<MobaPassiveSkillLifecycleService>();
            var passivePlans = new List<OngoingTriggerPlanEntry>();
            for (var index = 0; index < _rows.Length; index++)
            {
                registry.TryGet(_rows[index].ActorId, out var actor);
                passives.RestoreLocalBindings(actor, tick, _passives[index]);
                if (actor.hasOngoingTriggerPlans) passivePlans.AddRange(actor.ongoingTriggerPlans.Active);
            }
            /* 正式执行顺序中 ContinuousTick 早于计划收敛；首个追帧 Tick 前须完成静默订阅。 */
            services.Resolve<MobaTriggerPlanReconcileService>().Reconcile(passivePlans);
            ValidatePassiveSubscriptions(services);
            services.Resolve<MobaSkillCastRuntimeService>().RestoreRollbackSnapshot(in _casts);
            services.Resolve<MobaSkillEconomyService>().RestoreRollbackSnapshot(in _economy);
            if (_activeRunner != null)
            {
                var coordinator = services.Resolve<SkillCastCoordinator>();
                coordinator.ImportPreparedRunnerRollbackState(coordinator.PrepareRunnerState(_activeRunner), localRollback: true);
            }
            var colliders = GetColliders(registry);
            if ((Flight != null || _areaMetadata.Areas.Length != 0) &&
                !colliders.OrderBy(pair => pair.Value).Select(pair => pair.Key).SequenceEqual(_colliderActorOrder))
                throw new InvalidOperationException("候选区域的碰撞成员或遍历顺序不匹配。");
            if (Flight == null)
                ((ProjectileService)services.Resolve<IProjectileService>()).RestoreLocalAreaCut(new FrameIndex(tick), _areaPhysics, colliders);
            services.Resolve<MobaAreaRuntimeService>().RestoreRollbackCheckpoint(_areaMetadata);
            _motion.Restore(services, in _stamp);
            allocator.Reset(_nextActor);
        }

        private void ValidatePassiveSubscriptions(IWorldResolver services)
        {
            var subscriptions = services.Resolve<MobaTriggerPlanSubscriptionService>();
            var triggerPlans = services.Resolve<TriggerPlanJsonDatabase>();
            var owners = new List<long>();
            foreach (var bindings in _passives)
            foreach (var binding in bindings)
            foreach (var triggerId in binding.TriggerIds)
            {
                if (!triggerPlans.TryGetRecordByTriggerId(triggerId, out var trigger))
                    throw new InvalidOperationException($"被动 owner {binding.Owner} 缺少触发配置 {triggerId}。");
                if (trigger.Scope != TriggerPlanScope.OwnerBound || trigger.EventId == 0) continue;
                subscriptions.CopyOwnerKeysForTrigger(triggerId, owners);
                if (!owners.Contains(binding.Owner))
                    throw new InvalidOperationException($"被动 owner {binding.Owner} 缺少触发订阅 {triggerId}。");
            }
        }

        private static Dictionary<int, int> GetColliders(MobaActorRegistry registry)
        {
            var result = new Dictionary<int, int>();
            foreach (var id in registry.CopyActorIdsInOrder())
                if (registry.TryGet(id, out var actor) && actor.hasCollisionId)
                    result.Add(id, actor.collisionId.Value.Value);
            return result;
        }
    }

    internal sealed class LocalStateSyncConfirmedHealthProjection : IActorProjectionProducer
    {
        private readonly IActorProjectionProducer _prediction;
        private readonly Func<IActorProjectionProducer> _resolveAuthority;

        internal LocalStateSyncConfirmedHealthProjection(IActorProjectionProducer prediction, Func<IActorProjectionProducer> resolveAuthority)
        {
            _prediction = prediction;
            _resolveAuthority = resolveAuthority;
        }

        public ActorProjectionData ExtractFull(int actorId) => WithConfirmedHealth(_prediction.ExtractFull(actorId), _resolveAuthority());

        public ActorProjectionData ExtractSpawn(int actorId) => WithConfirmedHealth(_prediction.ExtractSpawn(actorId), _resolveAuthority());

        public void ExtractAll(List<ActorProjectionData> buffer)
        {
            _prediction.ExtractAll(buffer);
            var authority = _resolveAuthority();
            for (var index = 0; index < buffer.Count; ++index)
                buffer[index] = WithConfirmedHealth(buffer[index], authority);
        }

        private static ActorProjectionData WithConfirmedHealth(ActorProjectionData predicted, IActorProjectionProducer authority)
        {
            if (predicted.ActorId <= 0 || !predicted.Has(ActorProjectionFields.Hp)) return predicted;
            var confirmed = authority?.ExtractFull(predicted.ActorId) ?? default;
            var known = confirmed.ActorId == predicted.ActorId && confirmed.Has(ActorProjectionFields.Hp);
            return new ActorProjectionData(predicted.ActorId, predicted.PosX, predicted.PosY, predicted.PosZ,
                predicted.RotX, predicted.RotY, predicted.RotZ, predicted.RotW, predicted.ScaleX, predicted.ScaleY, predicted.ScaleZ,
                known ? confirmed.Hp : 0f, known ? confirmed.HpMax : 0f, predicted.TeamId, predicted.VelX, predicted.VelZ,
                predicted.Kind, predicted.Code, predicted.OwnerNetId, known ? predicted.Fields : predicted.Fields & ~ActorProjectionFields.Hp);
        }
    }

    internal readonly struct LocalStateSyncBattleCastObservation
    {
        internal readonly int Tick;
        internal readonly LocalStateSyncCastEconomy Economy;
        internal readonly Vec3 Position;
        internal readonly int? CastElapsedMs;
        internal readonly Quat? Rotation;
        internal readonly LocalStateSyncFlightObservation? Flight;

        internal LocalStateSyncBattleCastObservation(int tick, LocalStateSyncCastEconomy economy, Vec3 position,
            int? castElapsedMs = null, Quat? rotation = null, LocalStateSyncFlightObservation? flight = null)
        {
            Tick = tick;
            Economy = economy;
            Position = position;
            CastElapsedMs = castElapsedMs;
            Rotation = rotation;
            Flight = flight;
        }
    }

    /// <summary>
    /// 独占工厂提供的、已初始化的 Tick 0 正式战斗世界。
    /// 工厂装配独立离线配方，不接传输、权威句柄或外部表现订阅者。
    /// </summary>
    internal sealed class LocalStateSyncBattleCastWorld :
        ILocalStateSyncCastWorld<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>, ILocalStateSyncMovementWorld,
        ILocalStateSyncRemoteDirectionWorld, ILocalStateSyncPostReplayValidation
    {
        private static readonly ConditionalWeakTable<EntitasWorld, object> ClaimedWorlds = new();
        private readonly IWorld _authorityWorld;
        private readonly LocalStateSyncCastScope _scope;
        private readonly float _delta;
        private readonly Func<EntitasWorld> _create;
        private readonly bool _observeCastProgress;
        private readonly bool _observeActorPose;
        private readonly Func<EntitasWorld> _createEmptyRosterWorld;
        private readonly int _projectileMask;
        private EntitasWorld _world;
        private FrameTime _frame;
        private ActorEntity _actor;
        private MobaActorRegistry _actors;
        private SkillCastCoordinator _cast;
        private LocalStateSyncFlightObservation? _flight;
        private LocalStateSyncBattleRosterCut _roster;
        private int _firstSlot, _secondSlot;

        internal IWorld ProjectionWorld => _world;

        /// <summary>
        /// 首次命中候选的姿态及弹体仍取自预测世界，生命值由已提交权威投影提供。
        /// </summary>
        internal IActorProjectionProducer ResolveViewProjection(Func<IActorProjectionProducer> resolveAuthority)
        {
            if (_world?.Services == null || !_world.Services.TryResolve<IActorProjectionProducer>(out var prediction)) return null;
            return _roster?.Flight?.Hit == null ? prediction : new LocalStateSyncConfirmedHealthProjection(prediction, resolveAuthority);
        }

        /// <summary>
        /// 检查已恢复且追平但尚未发布的结算凭证候选。
        /// </summary>
        internal void ValidateSettledReceiptReplay() => _roster.ValidateSettledReceiptReplay(_world.Services);

        void ILocalStateSyncPostReplayValidation.ValidateInputFreeReplay() => ValidateSettledReceiptReplay();

        internal LocalStateSyncBattleCastWorld(in LocalStateSyncCastScope scope, float delta, Func<EntitasWorld> create,
            bool observeCastProgress = false, int projectileMask = 0, bool observeActorPose = false,
            Func<EntitasWorld> createEmptyRosterWorld = null, IWorld authorityWorld = null)
        {
            if (!(delta > 0f) || float.IsInfinity(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
            _scope = scope;
            _delta = delta;
            _create = create ?? throw new ArgumentNullException(nameof(create));
            _observeCastProgress = observeCastProgress;
            _observeActorPose = observeActorPose;
            _projectileMask = projectileMask;
            _createEmptyRosterWorld = createEmptyRosterWorld;
            _authorityWorld = authorityWorld;
        }

        internal LocalStateSyncBattleRosterCut PublishedRoster => _roster;

        public void Restore(LocalStateSyncBattleCastCut cut)
        {
            if (_world != null || cut.Tick < 0 || cut.Actor.ActorId != _scope.ActorId ||
                cut.Actor.OwnerNetId <= 0 || (ulong)cut.Actor.OwnerNetId != _scope.PlayerId ||
                cut.Actor.Kind != 1 || cut.Economy.First.Slot == cut.Economy.Second.Slot)
                throw new InvalidOperationException("候选截面不匹配施法者或两槽配置。");
            var plan = cut.BuildRecoveryPlan(_projectileMask);

            var assembly = cut.Roster is { HasAssembly: true } roster ? roster : null;
            var create = assembly == null ? _create : _createEmptyRosterWorld;
            var created = create?.Invoke() ?? throw new InvalidOperationException("未装配离线战斗世界。");
            /*
             * 包装实例不同不代表底层执行域独立。先拒绝权威世界和已被候选领取的世界，
             * 再接管释放责任；拒绝项不能被本候选恢复、装配或释放。弱键不延长世界寿命，
             * 领取记录不因释放撤销，防止已释放世界被另一包装重新采用。
             */
            lock (ClaimedWorlds)
            {
                if (ReferenceEquals(created, _authorityWorld) || ClaimedWorlds.TryGetValue(created, out _))
                    throw new InvalidOperationException("预测候选必须独占新的底层世界，不能复用权威或其他候选世界。");
                ClaimedWorlds.Add(created, new object());
            }
            _world = created;
            var services = _world.Services;
            assembly?.Assemble(services);
            _actors = services.Resolve<MobaActorRegistry>();
            _cast = services.Resolve<SkillCastCoordinator>();
            var economy = services.Resolve<MobaSkillEconomyService>();
            if (services.Resolve<IFrameTime>() is not FrameTime frame || frame.Frame.Value != 0 ||
                services.Resolve<IWorldClock>() is not WorldClock clock ||
                !_actors.MatchesEntityVersion(_scope.ActorId, _scope.EntityVersion) ||
                !_actors.TryGet(_scope.ActorId, out _actor) ||
                _cast.TryGetLatestRunning(_scope.ActorId, out _) || economy.PendingTransactionCount != 0)
                throw new InvalidOperationException("候选不是匹配的空闲战斗世界。");

            plan.Restore(new RecoveryContext(this, in cut, frame, clock));
            _roster = cut.Roster;
            _flight = cut.Projectile?.Observation;
            _frame = frame;
            _firstSlot = cut.Economy.First.Slot;
            _secondSlot = cut.Economy.Second.Slot;
        }

        /// <summary>
        /// 本次私有世界的导入目标，不进入快照或输入历史。
        /// </summary>
        internal sealed class RecoveryContext
        {
            private readonly LocalStateSyncBattleCastWorld _candidate;
            private readonly LocalStateSyncCastEconomy _economy;
            private readonly FrameTime _frame;
            private readonly WorldClock _clock;
            internal readonly LocalStateSyncCastScope Scope;
            internal readonly MobaActorStateImport ActorState;
            internal int Tick { get; }
            internal ActorEntity Actor => _candidate._actor;
            internal EntitasWorld World => _candidate._world;
            internal int ProjectileMask => _candidate._projectileMask;

            internal RecoveryContext(LocalStateSyncBattleCastWorld candidate, in LocalStateSyncBattleCastCut cut,
                FrameTime frame, WorldClock clock)
            {
                _candidate = candidate;
                _economy = cut.Economy;
                _frame = frame;
                _clock = clock;
                Scope = candidate._scope;
                ActorState = cut.Actor;
                Tick = cut.Tick;
            }

            internal void ValidateSingleActor(in LocalStateSyncCastEconomy economy)
            {
                if (_candidate._actors.CopyActorIdsInOrder().Count != 1)
                    throw new InvalidOperationException("单角色截面需要匹配的空闲战斗世界。");
                _candidate.ValidateSlot(economy.First);
                _candidate.ValidateSlot(economy.Second);
                var mana = Actor.resourceContainer.Value.Map[ResourceType.Mana];
                if (economy.ManaRaw < 0 || economy.ManaRaw > mana.LastMax.RawValue)
                    throw new InvalidOperationException("候选法力不在可恢复范围内。");
            }

            internal void ImportSingleActor(in LocalStateSyncCastEconomy economy)
            {
                var first = _candidate.ValidateSlot(economy.First);
                var second = _candidate.ValidateSlot(economy.Second);
                var mana = Actor.resourceContainer.Value.Map[ResourceType.Mana];
                var importer = new MobaLogicWorldStateImporter(_candidate._actors, null, null);
                var result = importer.ImportScopedFullSnapshot(new[] { ActorState }, Tick, new[] { Scope.ActorId });
                if (result.Updated != 1 || result.Failed != 0 || !_frame.AlignTo(new FrameIndex(Tick), _candidate._delta))
                    throw new InvalidOperationException("角色快照或候选时钟恢复失败。");

                mana.Current = Fixed64.FromRaw(economy.ManaRaw);
                MobaResourceAttributeContextProjector.RefreshRestored(Actor);
                RestoreCooldown(first, economy.First);
                RestoreCooldown(second, economy.Second);
                _clock.RestoreState(_frame.Time, _candidate._delta);
            }

            internal void AlignClock()
            {
                if (!_frame.AlignTo(new FrameIndex(Tick), _candidate._delta))
                    throw new InvalidOperationException("候选时钟恢复失败。");
                _clock.RestoreState(_frame.Time, _candidate._delta);
            }

            internal void ValidateRosterSlots()
            {
                _candidate.ValidateSlotIdentity(_economy.First);
                _candidate.ValidateSlotIdentity(_economy.Second);
            }
        }

        public bool TryStep(int tick, SkillInputEvent? input, out string rejection) =>
            Step(tick, input, null, out rejection);

        public bool TryStepMovement(int tick, in MobaActorIntent intent, out string rejection) =>
            Step(tick, null, intent, out rejection);

        bool ILocalStateSyncRemoteDirectionWorld.TryReadRemotePose(int actorId, int version, out Vec3 position, out Quat rotation)
        {
            position = default;
            rotation = default;
            if (!TryResolveRemoteActor(actorId, version, out var actor)) return false;
            position = actor.transform.Value.Position;
            rotation = actor.transform.Value.Rotation;
            return true;
        }

        bool ILocalStateSyncRemoteDirectionWorld.TrySetRemoteDirection(int actorId, int version, float dx, float dz)
        {
            if (!TryResolveRemoteActor(actorId, version, out var actor)) return false;
            if (actor.hasMoveInput && actor.moveInput.Dx == dx && actor.moveInput.Dz == dz) return true;
            actor.ReplaceMoveInput(dx, dz);
            return true;
        }

        private bool TryResolveRemoteActor(int actorId, int version, out ActorEntity actor)
        {
            actor = null;
            return _roster != null && actorId != _scope.ActorId && _actors.MatchesEntityVersion(actorId, version) &&
                _actors.TryGet(actorId, out actor) && actor.hasTransform && actor.hasMotion && !actor.hasActorBrain &&
                !actor.hasOwnerLink && actor.hasResourceContainer &&
                actor.resourceContainer.Value.Map[ResourceType.Hp].Current.RawValue > 0;
        }

        private bool Step(int tick, SkillInputEvent? input, MobaActorIntent? move, out string rejection)
        {
            rejection = null;
            if (_frame == null || tick != _frame.Frame.Value + 1 ||
                (move.HasValue && _roster?.SupportsLocalMovementInput != true) ||
                !_actors.MatchesEntityVersion(_scope.ActorId, _scope.EntityVersion)) return false;
            var hit = _roster?.Flight?.Hit;
            if (hit != null && (input.HasValue || move.HasValue || !hit.CanAdvance(_world.Services, _actor, _flight.HasValue)))
                return false;
            if (input is { } command && (command.TargetFrame != tick || command.Phase != SkillInputPhase.Press ||
                (_roster == null && (command.Slot != _firstSlot && command.Slot != _secondSlot)) ||
                (_roster != null && SkillRuntimeSlots.Find(_actor.skillLoadout.ActiveSkills, command.Slot) == null) ||
                (command.TargetActorId != 0 && (_roster == null
                    ? command.TargetActorId != _scope.ActorId : !_actors.Contains(command.TargetActorId))))) return false;

            _frame.StepTo(new FrameIndex(tick), _delta);
            if (move is { } direction && !MobaMoveInputCommandHandler.TryApplyDirection(_actor, _scope.ActorId, _cast, in direction))
                return false;
            if (input is { } press)
            {
                var result = _cast.TryHandleInputResult(_scope.ActorId, in press);
                if (!result.Success) rejection = result.Code;
            }
            _world.Tick(_delta);
            if (_projectileMask != 0)
            {
                var flight = LocalStateSyncProjectileCut.ReadFlight(_world, _scope.ActorId, _projectileMask, _actor,
                    out var projectile, _roster?.RoleCount ?? 1, hit);
                if (projectile == null) _flight = null;
                else
                {
                    var actorId = projectile.actorId.Value;
                    _flight = new LocalStateSyncFlightObservation(flight, actorId, _actors.GetEntityVersion(actorId), projectile.transform.Value);
                }
            }
            return (hit == null || hit.ReadHealth(_world.Services, _actor) > Fixed64.Zero) &&
                _actors.MatchesEntityVersion(_scope.ActorId, _scope.EntityVersion) &&
                _actors.TryGet(_scope.ActorId, out _) && (_roster != null ? _roster.MatchesRoster(_actors, _flight?.ActorId) :
                    _projectileMask != 0 || _actors.CopyActorIdsInOrder().Count == 1);
        }

        public LocalStateSyncBattleCastObservation Read() => new LocalStateSyncBattleCastObservation(_frame.Frame.Value,
            new LocalStateSyncCastEconomy(_actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(_firstSlot), ReadSlot(_secondSlot)), _actor.transform.Value.Position,
            _observeCastProgress && _cast.TryGetLatestRunning(_scope.ActorId, out var active) ? active.ElapsedMs : (int?)null,
            _roster != null || _observeActorPose ? _actor.transform.Value.Rotation : (Quat?)null, _flight);

        private ActiveSkillRuntime ValidateSlotIdentity(LocalStateSyncCastSlot state)
        {
            var slot = SkillRuntimeSlots.Find(_actor.skillLoadout.ActiveSkills, state.Slot);
            if (slot == null || state.SkillId <= 0 || state.EndMs < 0 || state.DurationMs < 0)
                throw new InvalidOperationException("候选槽冷却截面无效。");
            if (slot.SkillId != state.SkillId || slot.Level != state.Level)
                throw new InvalidOperationException("候选槽装载身份变化。");
            return slot;
        }

        private ActiveSkillRuntime ValidateSlot(LocalStateSyncCastSlot state)
        {
            var slot = ValidateSlotIdentity(state);
            if (slot.ChargesConfigured || slot.CooldownGroupId != 0)
                throw new InvalidOperationException("候选槽装载身份变化或经济状态超出离线范围。");
            return slot;
        }

        private static void RestoreCooldown(ActiveSkillRuntime slot, LocalStateSyncCastSlot state)
        {
            slot.CooldownEndTimeMs = state.EndMs;
            slot.CooldownDurationMs = state.DurationMs;
        }

        private LocalStateSyncCastSlot ReadSlot(int number)
        {
            var slot = SkillRuntimeSlots.Find(_actor.skillLoadout.ActiveSkills, number);
            return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }

        public void Dispose()
        {
            var world = _world;
            _world = null;
            _frame = null;
            world?.Dispose();
        }
    }
}

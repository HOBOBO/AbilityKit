using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 显式网络预测绑定的首次装配。只交付尚未导入截面的私有初始世界一次；
    /// 后续请求仍经原工厂创建独立世界。绑定失败或提前退役只释放未交付的实例。
    /// </summary>
    internal sealed class LocalStateSyncCandidateBootstrap : IDisposable
    {
        private Func<EntitasWorld> _create;
        private EntitasWorld _ready;
        internal LocalStateSyncSkillRecoverySettings Settings { get; }

        internal LocalStateSyncCandidateBootstrap(Func<EntitasWorld> create)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
            var world = create() ?? throw new InvalidOperationException("候选初始化未返回世界。");
            try
            {
                Settings = world.Services.Resolve<LocalStateSyncSkillRecoverySettings>() ??
                    throw new InvalidOperationException("候选初始化缺少技能恢复设置。");
                _ready = world;
            }
            catch
            {
                world.Dispose();
                throw;
            }
        }

        internal EntitasWorld Take()
        {
            var create = _create ?? throw new ObjectDisposedException(nameof(LocalStateSyncCandidateBootstrap));
            var world = _ready;
            _ready = null;
            return world ?? create();
        }

        /// <summary>
        /// 撤销工厂入口，不触及已移交给候选恢复链的世界。
        /// </summary>
        public void Dispose()
        {
            _create = null;
            var world = _ready;
            _ready = null;
            world?.Dispose();
        }
    }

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
        private readonly LocalStateSyncCharacterHfsmCut _characterHfsm;

        private LocalStateSyncBattleCastCoverage(LocalStateSyncCastStamp? settledStamp, LocalStateSyncWindupCut windup,
            LocalStateSyncBattleRosterCut roster = null, LocalStateSyncCharacterHfsmCut characterHfsm = null)
        {
            _settledStamp = settledStamp;
            Windup = windup;
            Roster = roster;
            _characterHfsm = characterHfsm;
        }

        /// <summary>
        /// 离线供给方已确认同一刻没有在途施法，且配方排除了未来调度和其他未覆盖依赖。
        /// </summary>
        internal static LocalStateSyncBattleCastCoverage Settled(in LocalStateSyncCastStamp stamp,
            LocalStateSyncCharacterHfsmCut characterHfsm = null) => new(stamp, null, characterHfsm: characterHfsm);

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
                    covered, true, covered && roster.RequiresInputFreeReplay);
            }

            var castCovered = Matches(in stamp);
            var windup = castCovered ? Windup : null;
            var projectileCovered = projectileMask == 0 ? projectile == null :
                projectile != null && windup == null && !movementEnabled && projectile.Matches(in stamp, projectileMask, rows);
            return (new LocalStateSyncBattleCastCut(stamp.Tick, actor, windup?.Economy ?? economy, windup,
                    projectileCovered ? projectile : null, characterHfsm: _characterHfsm),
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
        internal readonly LocalStateSyncCharacterHfsmCut CharacterHfsm;

        internal LocalStateSyncBattleCastCut(int tick, MobaActorStateImport actor, LocalStateSyncCastEconomy economy,
            LocalStateSyncWindupCut windup = null,
            LocalStateSyncProjectileCut projectile = null, LocalStateSyncBattleRosterCut roster = null,
            LocalStateSyncCharacterHfsmCut characterHfsm = null)
        {
            Tick = tick;
            Actor = actor;
            Economy = economy;
            Windup = windup;
            Projectile = projectile;
            Roster = roster;
            CharacterHfsm = characterHfsm;
        }

        internal LocalStateSyncBattleCastObservation Observe() => new LocalStateSyncBattleCastObservation(
            Tick, Economy, new Vec3(Actor.PosX, Actor.PosY, Actor.PosZ), Windup?.ElapsedMs,
            flight: Projectile?.Observation, motionCount: Roster?.ActiveMotionCount ?? 0,
            runnerCount: Roster?.ActiveRunnerCount ?? 0, buffCount: Roster?.ActiveBuffCount ?? 0);

        internal LocalStateSyncBattleRecoveryPlan BuildRecoveryPlan(int projectileMask)
        {
            if (projectileMask == 0 ? Projectile != null : Projectile == null || Windup != null)
                throw new InvalidOperationException("候选缺少匹配的独立弹体截面。");
            if ((Roster != null && !ReferenceEquals(Roster.Flight, Projectile)) ||
                (Roster == null && Projectile?.IsRosterFlight == true))
                throw new InvalidOperationException("名单与弹体必须封存于同次组合截面。");
            var units = new List<ILocalStateSyncBattleRecoveryUnit>(4)
            {
                Roster is { } roster ? (ILocalStateSyncBattleRecoveryUnit)roster : new SingleActorBaseline(Economy, CharacterHfsm, Windup),
            };
            if (Windup != null) units.Add(Windup);
            if (Projectile != null) units.Add(Projectile);
            return new LocalStateSyncBattleRecoveryPlan(units);
        }

        private sealed class SingleActorBaseline : ILocalStateSyncBattleRecoveryUnit
        {
            private readonly LocalStateSyncCastEconomy _economy;
            private readonly LocalStateSyncCharacterHfsmCut _hfsm;
            private readonly LocalStateSyncWindupCut _windup;
            internal SingleActorBaseline(LocalStateSyncCastEconomy economy, LocalStateSyncCharacterHfsmCut hfsm, LocalStateSyncWindupCut windup)
            { _economy = economy; _hfsm = hfsm; _windup = windup; }

            public LocalStateSyncRecoveryState Owns => LocalStateSyncRecoveryState.ActorBaseline | LocalStateSyncRecoveryState.NarrowBaseline;
            public LocalStateSyncRecoveryState Requires => LocalStateSyncRecoveryState.None;
            public void Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target)
            {
                target.ValidateSingleActor(_economy);
                if (_hfsm == null) return;
                if (_windup != null) _windup.ValidateCharacter(_hfsm, target.World.Services, target.Scope.ActorId, target.Scope.EntityVersion);
                else _hfsm.Validate(target.World.Services, new[] { target.Scope.ActorId }, new[] { target.Scope.EntityVersion },
                    Array.Empty<MobaExecutionContextNode>(), null);
            }
            public void Import(LocalStateSyncBattleCastWorld.RecoveryContext target)
            {
                target.ImportSingleActor(_economy);
                _hfsm?.Restore(target.World.Services);
            }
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
        internal readonly int MotionCount;
        internal readonly int RunnerCount, BuffCount;

        internal LocalStateSyncBattleCastObservation(int tick, LocalStateSyncCastEconomy economy, Vec3 position,
            int? castElapsedMs = null, Quat? rotation = null, LocalStateSyncFlightObservation? flight = null, int motionCount = 0,
            int runnerCount = 0, int buffCount = 0)
        {
            Tick = tick;
            Economy = economy;
            Position = position;
            CastElapsedMs = castElapsedMs;
            Rotation = rotation;
            Flight = flight;
            MotionCount = motionCount;
            RunnerCount = runnerCount; BuffCount = buffCount;
        }
    }

    /// <summary>
    /// 独占工厂提供的、已初始化的 Tick 0 正式战斗世界。
    /// 工厂装配独立离线配方，不接传输、权威句柄或外部表现订阅者。
    /// </summary>
    internal sealed class LocalStateSyncBattleCastWorld :
        ILocalStateSyncCastWorld<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>, ILocalStateSyncMovementWorld,
        ILocalStateSyncRemoteDirectionWorld, ILocalStateSyncPostReplayValidation, ILocalStateSyncBatchWorld,
        ILocalStateSyncRestoreDiagnostics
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

        /// <summary>
        /// 显式开启本次候选的恢复耗时和分配诊断，默认关闭。
        /// </summary>
        public bool MeasureRestore { get; set; }
        /// <summary>
        /// 成功导入后的阶段耗时使用 Stopwatch Tick，分配量仅统计当前线程。
        /// </summary>
        public (long WorldCreate, long Assemble, long Import, long AllocatedBytes)? RestoreTiming { get; private set; }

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

        internal sealed class CommittedRosterStart : IMobaGameStartPort
        {
            public MobaGameStartResult TryStartGame(in MobaGameStartSpec spec) => MobaGameStartResult.Success;
            public void Dispose() { }
        }

        public void Restore(LocalStateSyncBattleCastCut cut)
        {
            if (_world != null || cut.Tick < 0 || cut.Actor.ActorId != _scope.ActorId ||
                cut.Actor.OwnerNetId <= 0 || (ulong)cut.Actor.OwnerNetId != _scope.PlayerId ||
                cut.Actor.Kind != 1 || cut.Economy.First.Slot == cut.Economy.Second.Slot)
                throw new InvalidOperationException("候选截面不匹配施法者或两槽配置。");
            var plan = cut.BuildRecoveryPlan(_projectileMask);

            var assembly = cut.Roster is { HasAssembly: true } roster ? roster : null;
            var create = assembly == null ? _create : _createEmptyRosterWorld;
            var measure = MeasureRestore;
            RestoreTiming = null;
            var allocated = measure ? GC.GetAllocatedBytesForCurrentThread() : 0;
            var createStart = measure ? Stopwatch.GetTimestamp() : 0;
            var created = create?.Invoke() ?? throw new InvalidOperationException("未装配离线战斗世界。");
            var createEnd = measure ? Stopwatch.GetTimestamp() : 0;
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
            var committedStart = services.TryResolve<IMobaGameStartPort>(out var start) && start is CommittedRosterStart;
            if (assembly != null) assembly.Assemble(services);
            else if (committedStart)
                (cut.Roster ?? throw new InvalidOperationException("网络候选缺少名单。")).AssembleCommittedMovement(services);
            _actors = services.Resolve<MobaActorRegistry>();
            _cast = services.Resolve<SkillCastCoordinator>();
            var economy = services.Resolve<MobaSkillEconomyService>();
            if (services.Resolve<IFrameTime>() is not FrameTime frame || frame.Frame.Value != 0 ||
                services.Resolve<IWorldClock>() is not WorldClock clock ||
                !_actors.MatchesEntityVersion(_scope.ActorId, _scope.EntityVersion) ||
                !_actors.TryGet(_scope.ActorId, out _actor) ||
                _cast.TryGetLatestRunning(_scope.ActorId, out _) || economy.PendingTransactionCount != 0)
                throw new InvalidOperationException("候选不是匹配的空闲战斗世界。");

            var importStart = measure ? Stopwatch.GetTimestamp() : 0;
            plan.Restore(new RecoveryContext(this, in cut, frame, clock));
            if (committedStart)
                services.Resolve<IMobaBattleRunGateCommitter>().SetInGame("committed roster restored");
            _roster = cut.Roster;
            _flight = cut.Projectile?.Observation;
            _frame = frame;
            _firstSlot = cut.Economy.First.Slot;
            _secondSlot = cut.Economy.Second.Slot;
            if (measure) RestoreTiming = (createEnd - createStart, importStart - createEnd,
                Stopwatch.GetTimestamp() - importStart, GC.GetAllocatedBytesForCurrentThread() - allocated);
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
            StepSingle(tick, input, null, out rejection);

        public bool TryStepMovement(int tick, in MobaActorIntent intent, out string rejection) =>
            StepSingle(tick, null, intent, out rejection);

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

        private bool StepSingle(int tick, SkillInputEvent? input, MobaActorIntent? move, out string rejection)
        {
            var commands = input is { } press ? new[] { new LocalStateSyncTickCommand(in press) }
                : move is { } direction ? new[] { new LocalStateSyncTickCommand(tick, 0, _scope.EntityVersion, direction.MoveX, direction.MoveZ) }
                : Array.Empty<LocalStateSyncTickCommand>();
            return StepCommands(tick, commands, out rejection);
        }

        /// <summary>
        /// 同一批次经领域结构预检后按序执行原输入入口，只推进一次正式世界。
        /// </summary>
        public bool TryStepBatch(LocalStateSyncTickInputs batch, out string rejection)
        {
            rejection = null;
            return batch != null && !batch.HasBarrier && batch.Scope.Matches(in _scope) && StepCommands(batch.Tick, batch, out rejection);
        }

        private bool StepCommands(int tick, IReadOnlyList<LocalStateSyncTickCommand> commands, out string rejection)
        {
            rejection = null;
            if (_frame == null || tick != _frame.Frame.Value + 1 ||
                !_actors.MatchesEntityVersion(_scope.ActorId, _scope.EntityVersion)) return false;
            var hit = _roster?.Flight?.Hit;
            if (hit != null && (commands.Count != 0 || !hit.CanAdvance(_world.Services, _actor, _flight.HasValue))) return false;
            /* 整批领域结构预检先于帧时钟和任何玩法写入；业务拒绝仍在正式入口中逐项裁决。 */
            foreach (var item in commands)
            {
                if (item.Move.HasValue && _roster?.SupportsLocalMovementInput != true) return false;
                if (item.Press is { } command && (command.TargetFrame != tick || command.Phase != SkillInputPhase.Press ||
                    (_roster == null && command.Slot != _firstSlot && command.Slot != _secondSlot) ||
                    (_roster != null && SkillRuntimeSlots.Find(_actor.skillLoadout.ActiveSkills, command.Slot) == null) ||
                    (command.TargetActorId != 0 && (_roster == null
                        ? command.TargetActorId != _scope.ActorId : !_actors.Contains(command.TargetActorId))))) return false;
            }
            _frame.StepTo(new FrameIndex(tick), _delta);
            foreach (var item in commands)
            {
                if (item.Move is { } direction)
                {
                    if (!MobaMoveInputCommandHandler.TryApplyDirection(_actor, _scope.ActorId, _cast, in direction)) return false;
                }
                else if (item.Press is { } press)
                {
                    var result = MobaSkillInputCommandHandler.ApplyInput(_cast, _scope.ActorId,
                        _roster?.ObservesExecution == true ? _scope.EntityVersion : 0, tick, in press);
                    if (!result.Success) rejection = rejection == null ? result.Code : rejection + ";" + result.Code;
                }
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
            _roster != null || _observeActorPose ? _actor.transform.Value.Rotation : (Quat?)null, _flight,
            _world.Services.Resolve<MobaContinuousManager>().GetAllContinuous().Count(instance => instance is AbilityKit.Demo.Moba.Services.Motion.MobaMotionContinuousRuntime),
            _roster?.ObservesExecution == true ? _world.Services.Resolve<MobaContinuousManager>().GetAllContinuous().Count(instance => instance is SkillPipelineContinuousRuntime) : 0,
            _roster?.ObservesExecution == true ? _world.Services.Resolve<MobaContinuousManager>().GetAllContinuous().Count(instance => instance is AbilityKit.Demo.Moba.Services.Buffs.Runtime.BuffContinuousRuntime) : 0);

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

using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Logging;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.HFSM.Definition;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Room;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Network.Runtime.Sync;
using AbilityKit.Network.Sdk;

namespace AbilityKit.Game.Flow
{
    internal interface IBattleAuthoritativeWorldRecoveryPort
    {
        void Configure(
            in BattleStartPlan plan,
            BattleContext context,
            float fixedDeltaSeconds,
            Func<WorldId, int> resolveIdealFrameLimit,
            Func<bool> shouldForceHashMismatch);

        bool TryImport(in GatewayStateSyncSnapshot snapshot);
        bool TryApplyAuthoritativeState(in GatewayStateSyncSnapshot snapshot);
        bool TryCommitAuthoritativeState(in GatewayStateSyncSnapshot snapshot);
        void ResetAfterReconnect();
    }

    internal sealed class BattleAuthoritativeWorldRecoveryPort
        : IBattleAuthoritativeWorldRecoveryPort
    {
        private readonly BattleSimulationRuntime _simulation;
        private readonly BattleSessionHandles _handles;
        private readonly HashSet<int> _managedActorIds = new HashSet<int>();
        private HashSet<int> _committedProjectionActorIds = new HashSet<int>();
        internal IWorld AuthorityWorld => _handles.RemoteDriven.World;
        private IWorld _managedWorld;
        private CommittedActorProjection _committedProjection;
        private BattleStartPlan _plan;
        private BattleContext _context;
        private float _fixedDeltaSeconds;
        private Func<WorldId, int> _resolveIdealFrameLimit;
        private Func<bool> _shouldForceHashMismatch;

        internal BattleAuthoritativeWorldRecoveryPort(
            BattleSimulationRuntime simulation,
            BattleSessionHandles handles)
        {
            _simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            _handles = handles ?? throw new ArgumentNullException(nameof(handles));
        }

        public void Configure(
            in BattleStartPlan plan,
            BattleContext context,
            float fixedDeltaSeconds,
            Func<WorldId, int> resolveIdealFrameLimit,
            Func<bool> shouldForceHashMismatch)
        {
            _plan = plan;
            ResetImportScope();
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _fixedDeltaSeconds = fixedDeltaSeconds;
            _resolveIdealFrameLimit = resolveIdealFrameLimit ?? throw new ArgumentNullException(nameof(resolveIdealFrameLimit));
            _shouldForceHashMismatch = shouldForceHashMismatch ?? throw new ArgumentNullException(nameof(shouldForceHashMismatch));
        }

        public bool TryImport(in GatewayStateSyncSnapshot snapshot)
        {
            if (_context == null || _handles.Session == null || !AdmitAuthoritativeFrame(snapshot.Frame)) return false;

            _simulation.StartRemoteDriven(
                _plan,
                _context,
                _fixedDeltaSeconds,
                _resolveIdealFrameLimit,
                _shouldForceHashMismatch);

            var world = _handles.RemoteDriven.World;
            var importer = _handles.RemoteDriven.Capabilities.StateImporter;
            if (world == null || importer == null)
            {
                Log.Warning(
                    "[BattleAuthoritativeWorldRecoveryPort] Remote-driven importer is unavailable.");
                return false;
            }

            var result = ImportAuthoritativeState(importer, world, in snapshot);
            if (result.Failed > 0)
            {
                Log.Warning(
                    $"[BattleAuthoritativeWorldRecoveryPort] Import incomplete. " +
                    $"frame={snapshot.Frame} failed={result.Failed}");
                ResetAfterReconnect();
                return false;
            }

            if (_plan.UsesStateSyncAuthority) return true;

            var runtime = _handles.RemoteDriven.Runtime;
            if (runtime == null ||
                !runtime.Features.TryGetFeature<IClientPredictionBaselineControl>(out var baseline) ||
                baseline == null ||
                !baseline.TryRebase(world.Id, new FrameIndex(snapshot.Frame)))
            {
                Log.Warning(
                    $"[BattleAuthoritativeWorldRecoveryPort] Prediction rebase failed. " +
                    $"frame={snapshot.Frame} worldId={world.Id.Value}");
                ResetAfterReconnect();
                return false;
            }

            _simulation.RemoteDrivenLastTickedFrame = snapshot.Frame;
            return true;
        }

        public bool TryApplyAuthoritativeState(in GatewayStateSyncSnapshot snapshot)
        {
            if (!AdmitAuthoritativeFrame(snapshot.Frame)) return false;
            var importer = _handles.RemoteDriven.Capabilities.StateImporter;
            if (importer == null)
            {
                Log.Warning(
                    $"[BattleAuthoritativeWorldRecoveryPort] Authoritative state apply skipped. " +
                    $"frame={snapshot.Frame}");
                return false;
            }

            var result = ImportAuthoritativeState(importer, _handles.RemoteDriven.World, in snapshot);
            if (result.Failed == 0) return true;

            Log.Warning(
                $"[BattleAuthoritativeWorldRecoveryPort] Authoritative state apply incomplete. " +
                $"frame={snapshot.Frame} failed={result.Failed}");
            ResetAfterReconnect();
            return false;
        }

        private bool AdmitAuthoritativeFrame(int frame)
        {
            if (_plan.UsesStateSyncAuthority) return true;

            var world = _handles.RemoteDriven.World;
            var runtime = _handles.RemoteDriven.Runtime;
            if (world == null || runtime == null ||
                !runtime.Features.TryGetFeature<IClientPredictionRestoreFloor>(out var boundary) || boundary == null ||
                !boundary.TryGetRestoreFloor(world.Id, out var floor) || frame >= floor.Value)
                return true;

            Log.Warning($"[BattleAuthoritativeWorldRecoveryPort] Rejected state below restore floor. frame={frame} floor={floor.Value}");
            return false;
        }

        /// <summary>
        /// 逻辑导入和快照基线提交均成功后，才发布状态同步世界的权威 Tick。
        /// </summary>
        public bool TryCommitAuthoritativeState(in GatewayStateSyncSnapshot snapshot)
        {
            if (!_plan.UsesStateSyncAuthority) return true;
            if (!StateSyncWorldRuntime.TryCommitTick(_handles.RemoteDriven.World, snapshot.Frame, _fixedDeltaSeconds))
                return false;

            _committedProjectionActorIds.Clear();
            if (UsesScopedLogicImport(in _plan))
                _committedProjectionActorIds.UnionWith(_managedActorIds);
            else if (snapshot.Actors != null)
                foreach (var actor in snapshot.Actors)
                    _committedProjectionActorIds.Add(actor.ActorId);
            _simulation.RemoteDrivenLastTickedFrame = snapshot.Frame;
            return true;
        }

        internal IActorProjectionProducer ResolveCommittedProjection()
        {
            if (!_plan.UsesStateSyncAuthority || _handles.RemoteDriven.Capabilities.ProjectionProducer is not { } producer)
                return null;
            if (_committedProjection == null || !ReferenceEquals(_committedProjection.Source, producer))
            {
                MobaActorRegistry registry = null;
                _handles.RemoteDriven.World?.Services?.TryResolve(out registry);
                _committedProjection = new CommittedActorProjection(producer, _committedProjectionActorIds, registry);
            }
            return _committedProjection;
        }

        /// <summary>
        /// 权威快照控制对照视图的可见名单，字段仍从导入后的世界提取。
        /// 已排队退场但尚未物理清理的 Actor 不会留在对照轨。
        /// </summary>
        private sealed class CommittedActorProjection : IActorProjectionProducer
        {
            private readonly HashSet<int> _committedIds;
            private readonly MobaActorRegistry _registry;
            internal IActorProjectionProducer Source { get; }

            internal CommittedActorProjection(IActorProjectionProducer source, HashSet<int> committedIds, MobaActorRegistry registry)
            {
                Source = source;
                _committedIds = committedIds;
                _registry = registry;
            }

            public ActorProjectionData ExtractFull(int actorId) =>
                _committedIds.Contains(actorId) ? WithCharacterCode(Source.ExtractFull(actorId)) : default;

            public ActorProjectionData ExtractSpawn(int actorId) =>
                _committedIds.Contains(actorId) ? WithCharacterCode(Source.ExtractSpawn(actorId)) : default;

            public void ExtractAll(List<ActorProjectionData> buffer)
            {
                if (buffer == null) return;
                Source.ExtractAll(buffer);
                buffer.RemoveAll(IsOutsideCommittedScope);
                for (var index = 0; index < buffer.Count; index++)
                    buffer[index] = WithCharacterCode(buffer[index]);
            }

            /// <summary>
            /// 换人后导入的角色可能没有模型组件，表现配置号取自同一权威角色已导入的技能装载。
            /// </summary>
            private ActorProjectionData WithCharacterCode(ActorProjectionData row)
            {
                if (row.Kind != (int)SpawnEntityKind.Character || row.Code != 0 || _registry == null ||
                    !_registry.TryGet(row.ActorId, out var actor) || !actor.hasSkillLoadout || actor.skillLoadout.HeroId <= 0)
                    return row;
                return new ActorProjectionData(row.ActorId, row.PosX, row.PosY, row.PosZ,
                    row.RotX, row.RotY, row.RotZ, row.RotW, row.ScaleX, row.ScaleY, row.ScaleZ,
                    row.Hp, row.HpMax, row.TeamId, row.VelX, row.VelZ, row.Kind, actor.skillLoadout.HeroId,
                    row.OwnerNetId, row.Fields);
            }

            private bool IsOutsideCommittedScope(ActorProjectionData actor) => !_committedIds.Contains(actor.ActorId);
        }

        internal bool MatchesLocalCastActor(in LocalStateSyncCastScope scope)
        {
            var services = _handles.RemoteDriven.World?.Services;
            return _plan.UsesStateSyncAuthority && services != null &&
                services.TryResolve<MobaActorRegistry>(out var actors) && actors.TryGet(scope.ActorId, out _) &&
                actors.GetEntityVersion(scope.ActorId) == scope.EntityVersion;
        }

        /// <summary>
        /// 只使用已提交的权威名单过滤迟到的表现，不查询预测候选。
        /// </summary>
        internal bool MatchesCommittedDamageTarget(int actorId, int version)
        {
            var services = _handles.RemoteDriven.World?.Services;
            return _plan.UsesStateSyncAuthority && _committedProjectionActorIds.Contains(actorId) && services != null &&
                services.TryResolve<MobaActorRegistry>(out var actors) && actors.MatchesEntityVersion(actorId, version);
        }

        public void ResetAfterReconnect()
        {
            ResetImportScope();
            _simulation.DisposeRemoteDrivenWorld();
            if (_plan.UsesStateSyncAuthority) return;

            var reconcile = _context?.PredictionReconcileControl;
            if (reconcile == null) return;

            var worldId = _context.HasRuntimeWorldId
                ? _context.RuntimeWorldId
                : new WorldId(_plan.World.WorldId);
            if (string.IsNullOrWhiteSpace(worldId.Value)) return;

            reconcile.ResetReconcile(worldId);
            reconcile.SetReconcileEnabled(worldId, true);
        }

        private void ResetImportScope()
        {
            _managedWorld = null;
            _managedActorIds.Clear();
            _committedProjectionActorIds.Clear();
            _committedProjectionActorIds = new HashSet<int>();
            _committedProjection = null;
        }

        internal static bool UsesScopedLogicImport(in BattleStartPlan plan) =>
            string.Equals(plan.RemoteSyncCapabilities?.ProfileName, BattleReplicationRuntime.SyncProfileName,
                StringComparison.OrdinalIgnoreCase);

        internal static List<MobaActorStateImport> CreateLogicImports(
            IReadOnlyList<GatewayStateSyncActorSnapshot> actors, bool scoped)
        {
            var imports = new List<MobaActorStateImport>(actors.Count);
            for (var index = 0; index < actors.Count; index++)
            {
                var actor = actors[index];
                if (scoped && (actor.Kind == (int)SpawnEntityKind.Minion ||
                               actor.Kind == (int)SpawnEntityKind.Summon ||
                               actor.Kind == (int)SpawnEntityKind.Building)) continue;

                imports.Add(new MobaActorStateImport(
                    actor.ActorId, actor.X, actor.Y, actor.Z, actor.Rotation, actor.Hp, actor.HpMax,
                    actor.TeamId, actor.Kind, actor.Code, actor.OwnerNetId));
            }

            return imports;
        }

        private MobaStateImportResult ImportAuthoritativeState(
            MobaLogicWorldStateImporter importer,
            IWorld world,
            in GatewayStateSyncSnapshot snapshot)
        {
            var scoped = UsesScopedLogicImport(in _plan);
            if (scoped && !ReferenceEquals(world, _managedWorld))
            {
                ResetImportScope();
                _managedWorld = world;
            }

            var imports = CreateLogicImports(snapshot.Actors ?? Array.Empty<GatewayStateSyncActorSnapshot>(), scoped);
            if (snapshot.PlayerSkillBaseline != null)
            {
                var baseline = MobaStateSyncPlayerBaselineCodec.Decode(snapshot.PlayerSkillBaseline);
                var bindings = new Dictionary<int, MobaStateSyncPlayerBinding>();
                if (world?.Services == null ||
                    !world.Services.TryResolve<AbilityKit.Demo.Moba.Config.Core.MobaConfigDatabase>(out var config))
                    return new MobaStateImportResult { Failed = 1 };
                foreach (var binding in baseline.Players)
                    if (binding.ActorId > 0) bindings.Add(binding.ActorId, binding);
                for (int index = 0; index < imports.Count; index++)
                {
                    var actor = imports[index];
                    if (bindings.TryGetValue(actor.ActorId, out var binding))
                    {
                        if (!config.TryGetCharacter(binding.HeroId, out var character) || character == null ||
                            actor.Code != character.ModelId || binding.AttributeTemplateId != character.AttributeTemplateId)
                            return new MobaStateImportResult { Failed = 1 };
                        imports[index] = new MobaActorStateImport(actor.ActorId, actor.PosX, actor.PosY, actor.PosZ,
                            actor.Yaw, actor.Hp, actor.HpMax, actor.TeamId, actor.Kind, binding.HeroId,
                            actor.OwnerNetId, binding.EntityVersion);
                    }
                }
            }
            var requiresHfsm = snapshot.SchemaVersion >= 2 ||
                snapshot.PayloadOpCode == MobaCharacterHfsmRollbackProvider.DefaultKey ||
                snapshot.PayloadOpCode == MobaCharacterHfsmWireCodec.CompressedOpCode;
            MobaActorRegistry registry = null;
            StateMachineDefinition definition = null;
            AbilityKit.Demo.Moba.Services.StateMachine.MobaCharacterHfsmProfileCatalog profiles = null;
            if (world?.Services != null)
            {
                world.Services.TryResolve(out registry);
                world.Services.TryResolve(out definition);
                world.Services.TryResolve(out profiles);
            }
            var result = new MobaStateImportResult();
            if (requiresHfsm && registry == null)
            {
                Log.Warning("[BattleAuthoritativeWorldRecoveryPort] Character HFSM baseline is missing.");
                result.Failed++;
                return result;
            }

            try
            {
                var incoming = new Dictionary<int, MobaActorStateImport>();
                foreach (var actor in imports) incoming.Add(actor.ActorId, actor);
                StateMachineDefinition ResolveIncomingDefinition(int actorId)
                {
                    if (!incoming.TryGetValue(actorId, out var actor)) return null;
                    if (registry.TryGet(actorId, out var existing) && existing.hasSummonMeta)
                        return AbilityKit.Demo.Moba.Services.StateMachine.MobaCharacterHfsmProfile.CreateSummonDefinition();
                    return profiles?.Resolve(actor.Code) ?? definition;
                }
                if (requiresHfsm && !CharacterHfsmGatewayStateImporter.TryApply(
                        in snapshot, new MobaActorRegistry(), definition, profiles, ResolveIncomingDefinition))
                {
                    result.Failed++;
                    return result;
                }
                result = scoped
                    ? importer.ImportScopedFullSnapshot(imports, snapshot.Frame, _managedActorIds)
                    : importer.Import(imports, snapshot.Frame, isFullSnapshot: true);
                if (result.Failed == 0 && registry != null &&
                    !CharacterHfsmGatewayStateImporter.TryApply(in snapshot, registry, definition, profiles))
                    result.Failed++;

                if (scoped && result.Failed == 0)
                {
                    _managedActorIds.Clear();
                    for (var index = 0; index < imports.Count; index++)
                        _managedActorIds.Add(imports[index].ActorId);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("[BattleAuthoritativeWorldRecoveryPort] State import failed: " + ex.Message);
                result.Failed++;
            }
            return result;
        }
    }

    /// <summary>
    /// 负责单个远端复制代际的权威快照准入、断线恢复与全量状态请求。
    /// 项目恢复动作通过通用协调器和动作路由执行，避免各信号来源重复维护策略分支。
    /// </summary>
    internal sealed partial class AuthoritativeStateRecoveryRuntime :
        IDisposable,
        INetworkSessionRecoverySignalSink
    {
        private const string RecoveryCorrelationPrefix = "moba-recovery-generation:";
        private readonly RecoveryGenerationOperation _operation = new RecoveryGenerationOperation();
        private readonly BattleReplicationRuntime _replication;
        private readonly ReliableBattleEventDeliveryRuntime _reliableEvents;
        private readonly IBattleAuthoritativeWorldRecoveryPort _worldRecovery;
        private readonly NetworkSessionRecoveryCoordinator _sessionRecovery;
        private readonly NetworkSessionRecoveryActionRouter<bool> _recoveryActions;
        private IBattleRecoveryTransportOperations _transport;
        private BattleContext _context;
        private long _remoteInterpolationGeneration;
        private Action _firstFrameReceived;
        private long _lastReliableEventResyncWindowId = -1L;
        private long _reliableEventResyncSuppressedCount;
        private bool _usesMovementProof;
        private LocalPredictionBinding _localBinding;
        private bool _detachingGeneration;
        private LocalPredictionAdmission _lastBindingAdmission = UnboundPredictionAdmission;
        private ILocalStateSyncCastSession LocalCast => _localBinding?.Session;
        private static LocalPredictionAdmission UnboundPredictionAdmission => new LocalPredictionAdmission(
            LocalPredictionAdmissionState.Unbound, default, "no-binding");

        /// <summary>
        /// 宿主准入仅观察现有门禁；不代替领域预检或创建恢复请求。
        /// </summary>
        internal LocalPredictionAdmission PredictionAdmission => _localBinding?.Observe(
            _operation.IsCurrent(_localBinding.Scope.Generation),
            _operation.ConnectionRecoveryPending || _replication.PendingStateImport,
            _context?.CanSubmitGameplayInput == true) ?? _lastBindingAdmission;

        /// <summary>
        /// 当前已提交固定基线截面附带的证明。恢复中或当前截面缺少证明时为空。
        /// </summary>
        internal GatewayStateSyncMovementProof? CommittedMovementProof { get; private set; }

        /// <summary>
        /// 最近成功提交的有限技能证明；宿主须同时核对当前提交代际，不能将其用作输入确认。
        /// </summary>
        internal GatewayStateSyncSkillRecovery? CommittedSkillRecovery { get; private set; }
        internal byte[] CommittedCueBaseline { get; private set; }
        private StateSyncCommittedHudState _committedHudState;
        private object _committedHudOwner;

        internal bool TryGetNetworkCastScope(out LocalStateSyncCastScope scope)
        {
            scope = default;
            if (CommittedTiming is not { } timing || !_operation.IsCurrent(timing.Generation) ||
                _operation.ConnectionRecoveryPending || _replication.PendingStateImport ||
                CommittedSkillRecovery is not { } proof || proof.Tick != timing.Tick ||
                proof.SnapshotId != timing.SnapshotId || proof.StreamGeneration != timing.Stream ||
                _replication.Transport?.Options.StateSyncInputGeneration != proof.InputGeneration ||
                _context?.LocalActorId != proof.ActorId) return false;
            scope = new LocalStateSyncCastScope(timing.Generation, proof.WorldId, proof.StreamGeneration,
                proof.InputGeneration, proof.PlayerId, proof.ActorId, proof.EntityVersion);
            return true;
        }

        private readonly ISessionTickClock _timingClock;

        /// <summary>
        /// 最近一次成功权威提交的本地单调时间观测，只供诊断。
        /// 接收时间是本宿主处理入口时间，不含此前的传输排队；不代表服务器当前 Tick 或输入确认。
        /// </summary>
        internal StateSyncCommitTiming? CommittedTiming { get; private set; }

        /// <summary>
        /// 已提交快照的独立值观测。间隔只连接同代、同流且未经过全量恢复门禁的样本。
        /// ServerTicks 保留服务器原单位，不和本地 Stopwatch 时间直接相减。
        /// </summary>
        internal readonly struct StateSyncCommitTiming
        {
            internal readonly int Generation, Tick;
            internal readonly ulong WorldId;
            internal readonly Guid Stream;
            internal readonly bool UsesFixedBaseline;
            internal readonly long SnapshotId, ServerTicks;
            internal readonly double ReceivedSeconds, CommittedSeconds;
            internal readonly int? IntervalTicks;
            internal readonly double? ArrivalIntervalSeconds;

            internal StateSyncCommitTiming(int generation, in GatewayStateSyncSnapshot snapshot,
                double received, double committed, int? intervalTicks, double? arrivalInterval)
            {
                Generation = generation; Tick = snapshot.Frame; WorldId = snapshot.WorldId;
                Stream = snapshot.StateStreamGeneration; UsesFixedBaseline = snapshot.UsesFixedBaseline;
                SnapshotId = snapshot.SnapshotId; ServerTicks = snapshot.ServerTicks;
                ReceivedSeconds = received; CommittedSeconds = committed;
                IntervalTicks = intervalTicks; ArrivalIntervalSeconds = arrivalInterval;
            }
        }

        internal AuthoritativeStateRecoveryRuntime(
            BattleReplicationRuntime replication,
            ReliableBattleEventDeliveryRuntime reliableEvents,
            IBattleAuthoritativeWorldRecoveryPort worldRecovery,
            ISessionTickClock timingClock = null)
        {
            _replication = replication ?? throw new ArgumentNullException(nameof(replication));
            _reliableEvents = reliableEvents ?? throw new ArgumentNullException(nameof(reliableEvents));
            _worldRecovery = worldRecovery ?? throw new ArgumentNullException(nameof(worldRecovery));
            _timingClock = timingClock ?? new StopwatchSessionTickClock();
            _sessionRecovery = new NetworkSessionRecoveryCoordinator(
                new NetworkSessionRecoveryOptions
                {
                    // MOBA 的恢复信号已经由状态准入和可靠事件游标去重，保留每次失败的重试机会。
                    DuplicateSignalWindow = TimeSpan.Zero,
                    AllowEqualPriorityReplacement = true
                });
            _recoveryActions = new NetworkSessionRecoveryActionRouter<bool>(
                    new NetworkSessionRecoveryActionRouterOptions<bool>
                    {
                        UnhandledActionPolicy = NetworkSessionRecoveryUnhandledActionPolicy.ReturnUnhandled,
                        HandlerFailurePolicy = NetworkSessionRecoveryHandlerFailurePolicy.CaptureAndReturn
                    })
                .Register(
                    NetworkSessionRecoveryAction.WaitForReconnect,
                    (_, _) => Task.FromResult(true))
                .Register(
                    NetworkSessionRecoveryAction.RequestFullSnapshot,
                    ExecuteFullStateRecoveryAsync)
                .Register(
                    NetworkSessionRecoveryAction.RestoreReliableEventBaseline,
                    ExecuteFullStateRecoveryAsync);
        }

        internal bool PendingStateImport => _replication.PendingStateImport;
        internal long? RemotePlaybackTick => _replication.InterpolationController?.GetInterpolationDiagnostics().RemotePlaybackTicks;
        internal IActorProjectionProducer ResolveCommittedProjection() =>
            (_worldRecovery as BattleAuthoritativeWorldRecoveryPort)?.ResolveCommittedProjection();
        internal Task PendingExecution => _operation.PendingExecution;
        internal NetworkSessionRecoveryDecision RecoveryDecision =>
            _sessionRecovery.CurrentDecision;
        internal NetworkSessionRecoveryDiagnostics RecoveryDiagnostics =>
            _sessionRecovery.GetDiagnostics();
        internal long ReliableEventResyncSuppressedCount =>
            _reliableEventResyncSuppressedCount;

        public bool TryReport(
            in NetworkSessionRecoverySignal signal,
            out NetworkSessionRecoveryDecision decision)
        {
            return _sessionRecovery.TryReport(in signal, out decision);
        }

        internal Task<NetworkSessionRecoveryExecutionResult<bool>> ExecuteRecoveryDecisionAsync(
            NetworkSessionRecoveryDecision decision)
        {
            return _recoveryActions.ExecuteAsync(decision);
        }

        /// <summary>
        /// 在逻辑会话开始连接前绑定权威快照、重连与可靠事件入口；帧同步不进入该路径。
        /// </summary>
        internal void AttachStateSyncTransport(AbilityKit.Network.Battle.NetworkTransport transport,
            ulong worldId, IMobaReliableBattleEventCheckpointStore checkpointStore, BattleContext context,
            in BattleStartPlan plan, float fixedDeltaSeconds, Action<WireReliableBattleEvent> eventSink,
            Action firstFrameReceived)
        {
            if (_detachingGeneration)
                throw new InvalidOperationException("旧代尚在摘除资源，不能重入绑定传输。");
            if (!plan.UsesStateSyncAuthority || worldId == 0)
                throw new ArgumentException("A state-authority plan with a numeric world id is required.", nameof(plan));

            var checkpoint = plan.ReliableEventCheckpoint;
            if (!_replication.Build(transport, plan.World.TickRate, worldId, plan.Gateway.BattleId ?? string.Empty,
                in checkpoint, HandleSnapshot, HandleReliableEvents, HandleConnectionClosed,
                HandleConnectionEstablished, HandleAuthenticationFailed, plan.RemoteSyncCapabilities))
                Log.Warning("[AuthoritativeStateRecoveryRuntime] Reliable event checkpoint rejected for this battle.");

            try
            {
                BeginGeneration(new NetworkBattleRecoveryTransportOperations(transport), checkpointStore, context,
                    in plan, fixedDeltaSeconds, _ => 0, () => false, eventSink, firstFrameReceived);
            }
            catch
            {
                if (_context == null) _replication.Dispose();
                throw;
            }
        }

        internal void BeginGeneration(
            IBattleRecoveryTransportOperations transport,
            IMobaReliableBattleEventCheckpointStore checkpointStore,
            BattleContext context,
            in BattleStartPlan plan,
            float fixedDeltaSeconds,
            Func<WorldId, int> resolveIdealFrameLimit,
            Func<bool> shouldForceHashMismatch,
            Action<WireReliableBattleEvent> eventSink,
            Action firstFrameReceived)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (_replication.ReliableEventCursor == null)
                throw new InvalidOperationException("Replication runtime must be built before recovery.");

            if (_detachingGeneration)
                throw new InvalidOperationException("旧代尚在摘除资源，不能重入开始代际。");
            EndGeneration();
            if (_context != null)
                throw new InvalidOperationException("清理回调已开始新的代际，拒绝覆盖该代。");
            _lastBindingAdmission = UnboundPredictionAdmission;
            _lastReliableEventResyncWindowId = -1L;
            _reliableEventResyncSuppressedCount = 0L;
            _operation.Begin();
            var generation = _operation.Generation;

            try
            {
                _transport = transport;
                _context = context;
                _firstFrameReceived = firstFrameReceived;
                _usesMovementProof = plan.UsesStateSyncAuthority && plan.Gateway.UseScopedStateSyncInput;
                _worldRecovery.Configure(
                    in plan,
                    context,
                    fixedDeltaSeconds,
                    resolveIdealFrameLimit,
                    shouldForceHashMismatch);
                if (!_operation.IsCurrent(generation))
                    throw new InvalidOperationException("初始化期间已被新代际取代。");
                _reliableEvents.BeginGeneration(
                    _replication.SyncSession,
                    _replication.ReliableEventCursor,
                    transport,
                    checkpointStore,
                    eventSink,
                    HandleReliableTimelineInvalidated);
                _replication.PendingStateImport = true;
                _operation.ConnectionRecoveryPending = false;
                context.SetGameplayInputBlocked(BattleGameplayInputBlockReason.AuthoritativeRecovery, true);
                context.InputRuntime.ResetTransientState();
                _remoteInterpolationGeneration = context.BeginRemoteInterpolation();
                _committedHudOwner = new object();
                context.BindCommittedHudInitialization(_committedHudOwner, TryInitializeCommittedHud);
            }
            catch
            {
                if (_operation.IsCurrent(generation))
                {
                    _replication.PendingStateImport = true;
                    context.SetGameplayInputBlocked(BattleGameplayInputBlockReason.AuthoritativeRecovery, true);
                    EndGeneration();
                }
                throw;
            }
        }

        internal void HandleSnapshot(object rawSnapshot) => HandleSnapshotCore(rawSnapshot, null);

        internal LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> HostedBattleCast =>
            _localBinding?.ReadInput == null ? null :
                LocalCast as LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>;

        /// <summary>
        /// 表现适配与当前显式预测绑定同寿命；不装配时继续直接发布权威基线。
        /// </summary>
        internal void BindPredictionPresentation(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session)
        {
            if (session == null || !ReferenceEquals(session, HostedBattleCast) ||
                !_operation.IsCurrent(session.Scope.Generation) || _context == null)
                throw new InvalidOperationException("表现只能绑定当前状态同步候选。");
            _localBinding.Presentation ??= new StateSyncPredictionPresentation(_context, session);
        }

        /// <summary>
        /// 在既有表现阶段写入候选姿态并发布变化的 Cue；不推进候选或输入时钟。
        /// </summary>
        internal void PresentPrediction() => _localBinding?.Presentation?.Present(this);

        /// <summary>
        /// 仅本地显式接入：由宿主固定步读取已定序的类型化命令，空值封存为空 Tick。
        /// 不替线上输入分配序号，也不发送命令。
        /// </summary>
        internal void BindHostedBattleCast(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            Func<int, (SkillInputEvent? Press, (long Sequence, float Dx, float Dz)? Move)> readInput)
        {
            if (session == null || !ReferenceEquals(session, LocalCast) || !_operation.IsCurrent(session.Scope.Generation) || _localBinding.ReadInput != null)
                throw new InvalidOperationException("仅可绑定当前状态同步会话拥有的战斗候选。");
            _localBinding.BindInput(readInput);
        }

        /// <summary>
        /// 只在下一个可推进的本地 Tick 消费点击，并从同代终结前缀之后分配序号。
        /// 正常输入路由不得重复消费，也不将未接入的瞄准释放或移动送往传输。
        /// </summary>
        internal void BindHostedHudBattleCast(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session)
        {
            var context = _context ?? throw new InvalidOperationException("本地 HUD 输入需要当前会话上下文。");
            var input = context.InputRuntime;
            var scope = session.Scope;
            var sequence = 0L;
            BindHostedBattleCast(session, tick =>
            {
                if (!input.UsesHostedStateSyncHud || !BattleHudInputSource.TryConsumeSkillClick(context, out var slot) ||
                    !session.HasPrediction || !input.TryResolveLocalActorId(out var actorId) ||
                    actorId != scope.ActorId || _worldRecovery is not BattleAuthoritativeWorldRecoveryPort authority ||
                    !authority.MatchesLocalCastActor(in scope))
                    return default;
                var economy = session.Observation.Economy;
                if (slot != economy.First.Slot && slot != economy.Second.Slot) return default;
                sequence = checked(Math.Max(sequence, session.TerminalThrough) + 1);
                var key = (int)(sequence % int.MaxValue);
                return (BattleInputCommandFactory.CreateSkillSlotPress(tick, slot, key == 0 ? 1 : key, sequence,
                    scope.EntityVersion, context.ActionInterruptEpoch), null);
            });
            _localBinding.UnbindInput = () => input.SetHostedStateSyncHud(false);
            input.SetHostedStateSyncHud(true);
        }

        /// <summary>
        /// 为当前本地验收会话声明独立的伤害事件流；不订阅候选世界的伤害回调。
        /// </summary>
        internal void BindHostedConfirmedDamage(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            Guid stream, Action<DamageEventData> present, Action unbind)
        {
            if (session == null || !ReferenceEquals(session, HostedBattleCast) ||
                !_operation.IsCurrent(session.Scope.Generation) || _localBinding.ConfirmedDamage != null ||
                _worldRecovery is not BattleAuthoritativeWorldRecoveryPort authority)
                throw new InvalidOperationException("确认伤害只能绑定到当前本地权威事件流。");
            _localBinding.ConfirmedDamage = new LocalStateSyncConfirmedDamageDelivery(stream, authority.MatchesCommittedDamageTarget, present);
            _localBinding.UnbindDamage = unbind;
        }

        /// <summary>
        /// 即使预测候选恢复失败，已经提交的权威事件仍能独立投递。
        /// </summary>
        internal bool DeliverHostedConfirmedDamage(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in LocalStateSyncConfirmedDamage damage) => session != null && ReferenceEquals(session, HostedBattleCast) &&
            session.HasBaseline && _operation.IsCurrent(session.Scope.Generation) && !_operation.ConnectionRecoveryPending &&
            !_replication.PendingStateImport && _localBinding.ConfirmedDamage?.TryConsume(session.AuthorityTick, in damage) == true;

        /// <summary>
        /// 固定步只推进本地候选，权威世界的时钟仍只由成功提交的快照推进。
        /// </summary>
        internal void TickHostedBattleCast()
        {
            var session = HostedBattleCast;
            var binding = _localBinding;
            if (session == null || binding.Clock != null || PredictionAdmission.State != LocalPredictionAdmissionState.Ready ||
                session.ClockTick == int.MaxValue) return;

            var tick = session.ClockTick + 1;
            try
            {
                var input = binding.ReadInput(tick);
                if (!ReferenceEquals(binding, _localBinding) || PredictionAdmission.State != LocalPredictionAdmissionState.Ready ||
                    session.ClockTick != tick - 1) return;
                if (input.Move is { } move
                        ? !input.Press.HasValue && session.AdvanceMovement(tick, move.Sequence, move.Dx, move.Dz)
                        : session.Advance(tick, input.Press)) return;
            }
            catch (Exception failure)
            {
                Log.Exception(failure, "本地状态同步输入读取失败，停止本代候选。");
            }

            if (ReferenceEquals(session, HostedBattleCast)) RetireLocalCast();
        }

        private void RetireLocalCast()
        {
            var binding = DetachLocalBinding();
            var failure = binding?.Retire();
            if (binding != null)
            {
                _pendingTeardown = CompleteEndGenerationAsync(Task.WhenAll(_pendingTeardown, binding.PendingRetirement), failure);
                _ = ObserveEndGenerationAsync(_pendingTeardown);
            }
            if (failure != null) Log.Exception(failure, "状态同步候选退役失败。");
        }

        private LocalPredictionBinding DetachLocalBinding()
        {
            var binding = _localBinding;
            _localBinding = null;
            if (binding != null)
                _lastBindingAdmission = new LocalPredictionAdmission(LocalPredictionAdmissionState.Retired,
                    binding.Scope, "binding-retired");
            return binding;
        }

        /// <summary>
        /// 离线投递时捕获的客户端会话代际，不能用快照 ID 或输入终结序号代替。
        /// </summary>
        internal int LocalReplayGeneration => _operation.Generation;

        /// <summary>
        /// 仅显式离线验收装配施法域；由当前恢复代际负责释放。
        /// </summary>
        internal LocalStateSyncCastSession<TAnchor, TObservation> AttachLocalCast<TAnchor, TObservation>(
            in LocalStateSyncCastScope scope, Func<ILocalStateSyncCastWorld<TAnchor, TObservation>> create,
            bool movementEnabled = false, int projectileMask = 0)
        {
            if (_detachingGeneration || !_operation.IsCurrent(scope.Generation) || LocalCast != null ||
                _replication.Transport?.Options.StateSyncInputGeneration != scope.InputGeneration ||
                _worldRecovery is not BattleAuthoritativeWorldRecoveryPort)
                throw new InvalidOperationException("本地施法必须装配到当前独立的状态同步代际。");
            var session = new LocalStateSyncCastSession<TAnchor, TObservation>(in scope, create, movementEnabled, projectileMask);
            _localBinding = new LocalPredictionBinding(in scope, session, () => session.HasBaseline,
                () => session.HasPrediction, projectileMask != 0);
            _committedHudState = null;
            return session;
        }

        /// <summary>
        /// 显式离线装配正式战斗候选，所有权交给当前恢复代际的施法会话。
        /// </summary>
        internal LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> AttachLocalBattleCast(
            in LocalStateSyncCastScope scope, float fixedDelta, Func<EntitasWorld> createWorld,
            bool observeCastProgress = false, bool movementEnabled = false, int projectileMask = 0, bool observeActorPose = false,
            Func<EntitasWorld> createEmptyRosterWorld = null)
        {
            if (createEmptyRosterWorld != null && (movementEnabled || projectileMask != 0))
                throw new InvalidOperationException("私有名单装配不与单角色运动或弹体截面混用。");
            var identity = scope;
            var session = AttachLocalCast<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in scope,
                () => new LocalStateSyncBattleCastWorld(in identity, fixedDelta, createWorld, observeCastProgress,
                    projectileMask, observeActorPose, createEmptyRosterWorld,
                    (_worldRecovery as BattleAuthoritativeWorldRecoveryPort)?.AuthorityWorld),
                movementEnabled, projectileMask);
            _localBinding.RosterAdmission = createEmptyRosterWorld == null ? null : new LocalRosterAdmission();
            return session;
        }

        /// <summary>
        /// 显式受控宿主将网络 section 绑定到唯一候选；输入由当前宿主唯一定序并发送一次。
        /// 该绑定不授予其他英雄、移动或派生机制恢复资格。
        /// </summary>
        internal void BindNetworkSkillRecovery(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            string fingerprint, int firstSlot, int secondSlot, int negotiatedRecoveryVersion = 0)
        {
            if (session == null || !ReferenceEquals(session, HostedBattleCast) || session.ProjectileMask == 0 ||
                session.MovementEnabled && negotiatedRecoveryVersion != 4 || string.IsNullOrWhiteSpace(fingerprint) || fingerprint.Length > 128 ||
                firstSlot <= 0 || secondSlot <= 0 || firstSlot == secondSlot)
                throw new InvalidOperationException("网络技能恢复需要显式绑定当前受限候选。");
            _localBinding.Negotiate(fingerprint, firstSlot, secondSlot);
        }

        private void AdoptCommittedNetworkSkill(in GatewayStateSyncSnapshot snapshot, in GatewayStateSyncSnapshot materialized)
        {
            var session = HostedBattleCast;
            if (session == null || !TryResolveCommittedCastOwner(session, in snapshot, in materialized, out _)) return;
            var measuredBinding = _localBinding;
            var measure = session.MeasureRecovery;
            var startedSeconds = measure ? _timingClock.NowSeconds : 0;
            var started = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var decoded = started;
            var decodedSection = false;
            var allocated = measure ? GC.GetAllocatedBytesForCurrentThread() : 0;
            var gc0 = measure ? GC.CollectionCount(0) : 0;
            var gc1 = measure ? GC.CollectionCount(1) : 0;
            var gc2 = measure ? GC.CollectionCount(2) : 0;
            LocalStateSyncCastResult? result = null;
            try
            {
                var scope = session.Scope;
                var configs = ((BattleAuthoritativeWorldRecoveryPort)_worldRecovery).AuthorityWorld.Services
                    .Resolve<AbilityKit.Demo.Moba.Config.Core.MobaConfigDatabase>();
                var value = LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in snapshot, in materialized,
                    in scope, configs, _localBinding?.NetworkFingerprint, session.ProjectileMask, _localBinding.FirstSlot,
                    _localBinding.SecondSlot, requireMovement: session.MovementEnabled);
                var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                    in value.Stamp, value.Cut, value.Cut.Observe());
                if (measure) decoded = System.Diagnostics.Stopwatch.GetTimestamp();
                decodedSection = true;
                var binding = _localBinding;
                var allowPrediction = !NetworkPredictionPaused && binding.NetworkInputFailure == null &&
                    (binding.Clock == null || binding.Clock.Evaluate(_timingClock.NowSeconds, session.ClockTick).Available);
                session.UsageTrace?.Record(allowPrediction ? "NextSnapshot:Ready" : "NextSnapshot:Blocked", session.ClockTick);
                result = session.Adopt(in anchor, value.Terminal, retainPredictionUntilReady: allowPrediction,
                    withdrawPreviousOnFailure: true, allowPrediction: allowPrediction,
                    deferCandidate: session.DeferNetworkCandidate);
#if UNITY_EDITOR
                if (result == LocalStateSyncCastResult.Published && ReferenceEquals(session, HostedBattleCast))
                    NetworkCandidatePublished?.Invoke();
#endif
                return;
            }
            catch (InvalidOperationException failure)
            {
                Log.Warning("网络技能恢复拒绝当前截面：" + failure.Message);
            }
            catch (ArgumentException failure)
            {
                Log.Warning("网络技能恢复值不合法：" + failure.Message);
            }
            finally
            {
                /*
                 * 仅保存本绑定最近一次已提交截面的测量，不参与准入或恢复。
                 * 导入或释放可以重入换代/新提交，旧尝试不得覆盖新提交的诊断。
                 * 当前线程分配量与进程级 GC 次数分列，不能据此归因全部 GC 成本。
                 */
                if (measure && ReferenceEquals(measuredBinding, _localBinding) &&
                    _operation.IsCurrent(measuredBinding.Scope.Generation) &&
                    CommittedTiming is { } committed && committed.SnapshotId == snapshot.SnapshotId &&
                    committed.Stream == snapshot.StateStreamGeneration)
                {
                    var completed = System.Diagnostics.Stopwatch.GetTimestamp();
                    measuredBinding.LastNetworkRecovery = (snapshot.SnapshotId, snapshot.Frame, startedSeconds,
                        _timingClock.NowSeconds, (decodedSection ? decoded : completed) - started,
                        decodedSection ? completed - decoded : 0, completed - started,
                        GC.GetAllocatedBytesForCurrentThread() - allocated,
                        GC.CollectionCount(0) - gc0, GC.CollectionCount(1) - gc1, GC.CollectionCount(2) - gc2, result);
                }
            }
            AdoptHostedAuthorityOnly(in snapshot, in materialized);
        }

        /// <summary>
        /// 先提交权威角色；只有同次提交的施法覆盖和终结证明才能进入恢复。
        /// 缺失或错配的覆盖只采用权威观测，不用随附证明裁剪输入。
        /// </summary>
        internal LocalStateSyncCastResult CommitLocalBattleCastSnapshot(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in GatewayStateSyncSnapshot snapshot, in LocalStateSyncCastStamp stamp, in LocalStateSyncCastEconomy economy,
            LocalStateSyncCastTerminalProof? terminal, in LocalStateSyncBattleCastCoverage coverage,
            LocalStateSyncProjectileCut projectile = null)
        {
            var deliveryStamp = stamp;
            var deliveryEconomy = economy;
            var deliveryCoverage = coverage;
            return CommitLocalCastActor(session, in snapshot, in stamp, (actor, materialized) =>
                AdoptLocalBattleCast(session, in deliveryStamp, in deliveryEconomy, terminal,
                    in deliveryCoverage, projectile, in actor, in materialized));
        }

        private LocalStateSyncCastResult AdoptLocalBattleCast(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in LocalStateSyncCastStamp stamp, in LocalStateSyncCastEconomy economy, LocalStateSyncCastTerminalProof? terminal,
            in LocalStateSyncBattleCastCoverage coverage, LocalStateSyncProjectileCut projectile,
            in GatewayStateSyncActorSnapshot actor, in GatewayStateSyncSnapshot materialized)
        {
            var state = new MobaActorStateImport(actor.ActorId, actor.X, actor.Y, actor.Z, actor.Rotation,
                actor.Hp, actor.HpMax, actor.TeamId, actor.Kind, actor.Code, actor.OwnerNetId);
            var delivery = coverage.ResolveDelivery(in stamp, in state, in economy, session.MovementEnabled,
                session.ProjectileMask, projectile, materialized.Actors);
            var admission = _localBinding?.RosterAdmission;
            var baseline = (session.PublishedWorld as LocalStateSyncBattleCastWorld)?.PublishedRoster ?? admission?.LastPublished;
            var changed = admission != null && baseline != null && !baseline.MatchesMembership(materialized.Actors);
            var allowed = delivery.Covered;
            if (admission != null)
            {
                admission.Observe(materialized.Actors);
                allowed &= delivery.Cut.Roster is { HasAssembly: true } roster && admission.Allows(baseline, roster, session.Scope.ActorId);
            }
            var cut = allowed ? delivery.Cut : new LocalStateSyncBattleCastCut(stamp.Tick, state, economy);
            var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                in stamp, cut, cut.Observe());
            var result = session.Adopt(in anchor, allowed ? terminal : null,
                changed || delivery.RetainPrevious, allowed && delivery.InputFree, withdrawPreviousOnFailure: changed);
            if (admission != null && ReferenceEquals(admission, _localBinding?.RosterAdmission) && result == LocalStateSyncCastResult.Published &&
                ReferenceEquals((session.PublishedWorld as LocalStateSyncBattleCastWorld)?.PublishedRoster, cut.Roster))
                admission.LastPublished = cut.Roster;
            return result;
        }

        /// <summary>
        /// 本地会话代际内记录已提交名单的退场 ID；候选失败也不能让这些 ID 重新进入。
        /// </summary>
        internal sealed class LocalRosterAdmission
        {
            private readonly HashSet<int> _retired = new();
            private HashSet<int> _present = new();
            internal LocalStateSyncBattleRosterCut LastPublished;

            internal void Observe(GatewayStateSyncActorSnapshot[] rows)
            {
                var next = new HashSet<int>();
                foreach (var row in rows) next.Add(row.ActorId);
                _present.ExceptWith(next);
                _retired.UnionWith(_present);
                _present = next;
            }

            internal bool Allows(LocalStateSyncBattleRosterCut baseline, LocalStateSyncBattleRosterCut roster, int localActorId) =>
                baseline == null ? _retired.Count == 0 : baseline.AllowsReplacement(roster, localActorId, _retired);
        }

        /// <summary>
        /// 在真实角色快照提交后才处理施法截面，终结证明独立于移动。
        /// </summary>
        internal LocalStateSyncCastResult CommitLocalCastSnapshot<TAnchor, TObservation>(
            LocalStateSyncCastSession<TAnchor, TObservation> session, in GatewayStateSyncSnapshot snapshot,
            in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor, LocalStateSyncCastTerminalProof? terminal)
        {
            var deliveryAnchor = anchor;
            return CommitLocalCastActor(session, in snapshot, in anchor.Stamp,
                (_, _) => session.Adopt(in deliveryAnchor, terminal));
        }

        private LocalStateSyncCastResult CommitLocalCastActor<TAnchor, TObservation>(
            LocalStateSyncCastSession<TAnchor, TObservation> session, in GatewayStateSyncSnapshot snapshot,
            in LocalStateSyncCastStamp stamp,
            Func<GatewayStateSyncActorSnapshot, GatewayStateSyncSnapshot, LocalStateSyncCastResult> adopt)
        {
            var scope = session.Scope;
            if (!ReferenceEquals(session, LocalCast) || !_operation.IsCurrent(scope.Generation) ||
                _operation.ConnectionRecoveryPending)
                return LocalStateSyncCastResult.Ignored;

            var result = LocalStateSyncCastResult.Ignored;
            var delivery = snapshot;
            var deliveryStamp = stamp;
            HandleSnapshotCore(snapshot, materialized =>
            {
                if (!TryResolveCommittedCastOwner(session, in delivery, in materialized, out var actor)) return;
                if (deliveryStamp.Revision != delivery.SnapshotId || deliveryStamp.Tick != materialized.Frame ||
                    !scope.Matches(in deliveryStamp.Scope))
                {
                    if (ReferenceEquals(session, HostedBattleCast))
                        AdoptHostedAuthorityOnly(in delivery, in materialized);
                    else session.Suspend();
                    return;
                }
                result = adopt(actor, materialized);
            });
            return result;
        }

        private bool TryResolveCommittedCastOwner<TAnchor, TObservation>(
            LocalStateSyncCastSession<TAnchor, TObservation> session, in GatewayStateSyncSnapshot snapshot,
            in GatewayStateSyncSnapshot materialized, out GatewayStateSyncActorSnapshot actor)
        {
            actor = default;
            var scope = session.Scope;
            if (!ReferenceEquals(session, LocalCast) || !_operation.IsCurrent(scope.Generation) ||
                _operation.ConnectionRecoveryPending) return false;

            if (!snapshot.UsesFixedBaseline || snapshot.WorldId != scope.WorldId || snapshot.StateStreamGeneration != scope.Stream ||
                !TryGetCommittedCastOwner(in materialized, in scope, out actor) ||
                !((BattleAuthoritativeWorldRecoveryPort)_worldRecovery).MatchesLocalCastActor(in scope))
            {
                RetireLocalCast();
                return false;
            }
            return true;
        }

        private bool TryGetCommittedCastOwner(in GatewayStateSyncSnapshot snapshot, in LocalStateSyncCastScope scope,
            out GatewayStateSyncActorSnapshot actor)
        {
            if (_localBinding?.NetworkFingerprint == null) return TryGetLocalCastOwner(in snapshot, in scope, out actor);
            actor = default;
            if (snapshot.PlayerSkillBaseline == null || snapshot.Actors == null) return false;
            try
            {
                var expected = scope.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var binding = AbilityKit.Protocol.Moba.StateSync.MobaStateSyncPlayerBaselineCodec.Decode(snapshot.PlayerSkillBaseline)
                    .Players.SingleOrDefault(value => value.PlayerId == expected);
                if (binding.ActorId != scope.ActorId || binding.EntityVersion != scope.EntityVersion) return false;
                foreach (var row in snapshot.Actors)
                    if (row.ActorId == binding.ActorId && row.Kind == (int)AbilityKit.Protocol.Moba.StateSync.SpawnEntityKind.Character &&
                        row.OwnerNetId == 0 && scope.PlayerId <= int.MaxValue)
                    {
                        actor = new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                            row.VelocityX, row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, binding.HeroId, (int)scope.PlayerId);
                        return true;
                    }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return false;
        }

        private void AdoptHostedAuthorityOnly(in GatewayStateSyncSnapshot snapshot, in GatewayStateSyncSnapshot materialized)
        {
            var session = HostedBattleCast;
            if (session == null || !TryResolveCommittedCastOwner(session, in snapshot, in materialized, out var actor)) return;
            var scope = session.Scope;
            var stamp = new LocalStateSyncCastStamp(in scope, materialized.Frame, snapshot.SnapshotId);
            AdoptLocalBattleCast(session, in stamp, default, null, default, null, in actor, in materialized);
        }

        private static bool TryGetLocalCastOwner(in GatewayStateSyncSnapshot snapshot, in LocalStateSyncCastScope scope,
            out GatewayStateSyncActorSnapshot actor)
        {
            if (snapshot.Actors != null)
                foreach (var entry in snapshot.Actors)
                    if (entry.ActorId == scope.ActorId && entry.OwnerNetId > 0 && (ulong)entry.OwnerNetId == scope.PlayerId)
                    {
                        actor = entry;
                        return true;
                    }
            actor = default;
            return false;
        }

        private void HandleSnapshotCore(object rawSnapshot, Action<GatewayStateSyncSnapshot> observeCommitted)
        {
            var receivedSeconds = _timingClock.NowSeconds;
            var snapshotAdmission = _replication.SnapshotAdmission;
            if (rawSnapshot is not GatewayStateSyncSnapshot snapshot ||
                snapshotAdmission == null)
            {
                return;
            }

            var authoritativeState = _replication.AuthoritativeSnapshotState;
            var generation = _operation.Generation;
            if (_detachingGeneration || !_operation.IsCurrent(generation)) return;
            GatewayStateSyncSnapshot fixedMaterialized = default;
            if (snapshot.UsesFixedBaseline)
            {
                if (!snapshotAdmission.IsExpectedWorld(snapshot.WorldId) || authoritativeState == null)
                    return;
                var status = authoritativeState.PrepareFixed(in snapshot, out fixedMaterialized);
                if (status != MobaSnapshotAdmissionStatus.Accepted)
                {
                    if (status == MobaSnapshotAdmissionStatus.BaselineRequired)
                    {
                        if (!RequireFullStateBaseline()) return;
                        ReportAndExecute(NetworkSessionRecoverySignalKind.SnapshotResyncRequired,
                            SyncHealthSeverity.Error, "snapshot-fixed-baseline-mismatch",
                            snapshotAdmission.LastAcceptedFrame);
                    }
                    return;
                }
            }
            else if (authoritativeState?.HasFixedStream == true)
            {
                return;
            }

            var admission = snapshot.UsesFixedBaseline
                ? snapshotAdmission.CheckFixed(in snapshot)
                : snapshotAdmission.Check(in snapshot);
            if (!admission.Accepted)
            {
                Log.Warning(
                    $"[AuthoritativeStateRecoveryRuntime] Snapshot rejected. " +
                    $"status={admission.Status} worldId={snapshot.WorldId} frame={snapshot.Frame}");
                if (admission.ShouldRequestFullResync)
                {
                    if (!RequireFullStateBaseline()) return;
                    ReportAndExecute(
                        NetworkSessionRecoverySignalKind.SnapshotResyncRequired,
                        SyncHealthSeverity.Error,
                        $"snapshot-admission:{admission.Status}",
                        admission.LastAcceptedFrame);
                }
                return;
            }

            var materialized = snapshot.UsesFixedBaseline
                ? fixedMaterialized
                : authoritativeState?.PrepareLegacy(in snapshot) ?? snapshot;
            MobaStateSyncPlayerBaselinePayload? playerBaseline = null;
            if (_context != null && _context.Plan.UsesStateSyncAuthority)
            {
                try
                {
                    var baseline = MobaStateSyncPlayerBaselineCodec.Decode(snapshot.PlayerSkillBaseline);
                    ValidatePlayerActors(in baseline, in materialized);
                    playerBaseline = baseline;
                }
                catch (Exception exception)
                {
                    Log.Warning($"[AuthoritativeStateRecoveryRuntime] Player baseline rejected: {exception.Message}");
                    FailSnapshotApplication(snapshot.Frame, "player-baseline-invalid");
                    return;
                }
            }

            var pendingStateImport = _replication.PendingStateImport;
            if (pendingStateImport)
            {
                if (!snapshot.IsFullSnapshot ||
                    !_worldRecovery.TryImport(in snapshot) ||
                    !_reliableEvents.AdoptAuthoritativeBaseline(
                        snapshot.EventEpoch,
                        snapshot.EventWatermark))
                {
                    _worldRecovery.ResetAfterReconnect();
                    FailSnapshotApplication(snapshot.Frame, "state-import-failed");
                    return;
                }
            }

            if (!pendingStateImport && !_worldRecovery.TryApplyAuthoritativeState(in materialized))
            {
                FailSnapshotApplication(snapshot.Frame, "state-apply-failed");
                return;
            }

            if (!_operation.IsCurrent(generation)) return;
            if (!_worldRecovery.TryCommitAuthoritativeState(in materialized))
            {
                _worldRecovery.ResetAfterReconnect();
                FailSnapshotApplication(snapshot.Frame, "state-tick-commit-failed");
                return;
            }

            if (snapshot.UsesFixedBaseline)
            {
                if (!_operation.IsCurrent(generation)) return;
                if (!snapshotAdmission.CommitFixed(in snapshot).Accepted)
                {
                    _worldRecovery.ResetAfterReconnect();
                    FailSnapshotApplication(snapshot.Frame, "state-admission-changed");
                    return;
                }

                authoritativeState?.CommitFixed(in snapshot, in materialized);
            }
            else
            {
                if (!snapshotAdmission.Admit(snapshot.WorldId, snapshot.Frame, snapshot.IsFullSnapshot,
                        MobaSnapshotAdmission.ResolveAdmissionSchema(in snapshot)).Accepted)
                {
                    _worldRecovery.ResetAfterReconnect();
                    FailSnapshotApplication(snapshot.Frame, "state-admission-changed");
                    return;
                }
                authoritativeState?.Apply(in snapshot);
            }
            if (!_operation.IsCurrent(generation)) return;
            ObserveCommittedTiming(generation, in snapshot, receivedSeconds, pendingStateImport);
            CommittedSkillRecovery = snapshot.SkillRecovery is { } skillProof && skillProof.Matches(in snapshot)
                ? skillProof : null;
            CommittedCueBaseline = snapshot.PresentationCueBaseline == null ? null : (byte[])snapshot.PresentationCueBaseline.Clone();
            if (!_operation.IsCurrent(generation)) return;
            ObservePredictionClockSnapshot(generation, in snapshot, receivedSeconds);
            if (playerBaseline is { } committedPlayers)
                _context.ApplyStateSyncPlayerBaseline(committedPlayers.Players);

            if (!_operation.IsCurrent(generation)) return;
            CommittedMovementProof = _usesMovementProof && !_operation.ConnectionRecoveryPending &&
                snapshot.MovementProof is { } proof && proof.Matches(in snapshot) &&
                ContainsMovementActor(in materialized, proof.ActorId) ? proof : null;

            _committedHudState = _localBinding == null && _context.Plan.UsesStateSyncAuthority
                ? new StateSyncCommittedHudState(generation, in snapshot, playerBaseline,
                    _context, _timingClock.NowSeconds)
                : null;

            if (pendingStateImport)
                FinishStateImport(snapshot.Frame);
            if (!_operation.IsCurrent(generation)) return;

            if (observeCommitted == null && _localBinding?.NetworkFingerprint != null)
            {
                TryBeginActorReplacement(in snapshot, in materialized);
                if (!_operation.IsCurrent(generation)) return;
                TryRebindNetworkHud(in snapshot, in materialized);
                if (!_operation.IsCurrent(generation)) return;
            }
            if (observeCommitted != null) observeCommitted(materialized);
            else if (_localBinding?.RecoveringProducer == true) _localBinding.Suspend();
            else if (_localBinding?.NetworkFingerprint != null) AdoptCommittedNetworkSkill(in snapshot, in materialized);
            else AdoptHostedAuthorityOnly(in snapshot, in materialized);
            if (!_operation.IsCurrent(generation)) return;

            PublishCommittedPresentation(generation, in snapshot, in materialized, playerBaseline);
        }

        /// <summary>
        /// 权威世界、复制游标及候选接纳完成后才向表现发布。
        /// 每个外部回调之后重新核对代际，不把旧提交写入重入创建的新会话。
        /// </summary>
        private void PublishCommittedPresentation(int generation, in GatewayStateSyncSnapshot snapshot,
            in GatewayStateSyncSnapshot materialized, MobaStateSyncPlayerBaselinePayload? playerBaseline)
        {
            var context = _context;
            var presentation = context?.FrameSnapshots;
            var routingGeneration = context?.SnapshotRoutingGeneration ?? 0;
            var worldId = context?.HasRuntimeWorldId == true ? context.RuntimeWorldId : default;
            /*
             * 同一次发布固定使用提交后的路由绑定；外部回调即使复用同一个分发器，
             * 重新绑定也会终止旧批次，不把剩余通道混入替换后的视图。
             */
            bool IsCurrent() => _operation.IsCurrent(generation) && ReferenceEquals(_context, context) &&
                (context == null || context.IsCurrentSnapshotRouting(routingGeneration, presentation));

            _firstFrameReceived?.Invoke();
            if (!IsCurrent()) return;
            var sample = new MobaRemoteSnapshotSample(
                materialized.WorldId,
                materialized.Frame,
                materialized.Actors);
            _replication.ReplicationPipeline?.ObserveRemote(in sample);
            if (!IsCurrent() || presentation == null) return;
            if (playerBaseline is { } committedSkills)
            {
                presentation.Feed(new FramePacket(worldId, new FrameIndex(snapshot.Frame), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.SkillState, committedSkills.Skills)));
            }
            if (!IsCurrent()) return;
            if (snapshot.PresentationCueBaseline is { Length: > 0 } cueBaseline &&
                _localBinding?.Presentation?.TryPublishCues(this) != true)
            {
                var cueSnapshot = new WorldStateSnapshot(MobaOpCodes.Snapshot.PresentationCue, cueBaseline);
                presentation.Feed(new FramePacket(worldId, new FrameIndex(snapshot.Frame), null, cueSnapshot));
            }
            if (!IsCurrent()) return;
            if (snapshot.ShieldStateBaseline is { Length: > 0 } shields)
                presentation.Feed(new FramePacket(worldId, new FrameIndex(snapshot.Frame), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.ShieldState, shields)));
            if (!IsCurrent()) return;
            if (snapshot.ActorIndicatorBaseline is { Length: > 0 } indicators)
                presentation.Feed(new FramePacket(worldId, new FrameIndex(snapshot.Frame), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.ActorIndicatorState, indicators)));
        }

        /// <summary>
        /// 仅向请求者初始化成功提交的持久 HUD 数据。每个回调后重新核验
        /// 消费者、路由、身份、恢复门禁与截面引用，重入更新不会混合两次提交。
        /// </summary>
        private bool TryInitializeCommittedHud(Func<bool> consumerCurrent,
            Action<int, WorldStateSnapshot> receive)
        {
            var state = _committedHudState;
            var context = _context;
            var owner = _committedHudOwner;
            if (state == null || context == null || consumerCurrent == null || receive == null) return false;
            var route = context.FrameSnapshots;
            var routingGeneration = context.SnapshotRoutingGeneration;
            var actorId = context.LocalActorId;
            var actorVersion = context.GetActorEntityVersion(actorId);
            var playerId = context.ResolveLocalControlPlayerId();
            bool IsCurrent() => ReferenceEquals(_committedHudState, state) &&
                ReferenceEquals(_context, context) && _operation.IsCurrent(state.Generation) &&
                context.IsCurrentCommittedHudInitialization(owner) &&
                _localBinding == null && !_replication.PendingStateImport &&
                !_operation.ConnectionRecoveryPending && context.Plan.UsesStateSyncAuthority &&
                _replication.SnapshotAdmission?.HasBaseline == true &&
                _replication.SnapshotAdmission.LastAcceptedFrame == state.Tick &&
                _replication.SnapshotAdmission.IsExpectedWorld(state.WorldId) &&
                route != null && context.IsCurrentSnapshotRouting(routingGeneration, route) &&
                context.LocalActorId == actorId && context.GetActorEntityVersion(actorId) == actorVersion &&
                string.Equals(context.ResolveLocalControlPlayerId(), playerId, StringComparison.OrdinalIgnoreCase) &&
                state.MatchesLocalActor(context) && consumerCurrent();

            if (!IsCurrent() || !state.TryRead(_timingClock.NowSeconds, out var channels)) return false;
            foreach (var channel in channels)
            {
                if (!IsCurrent()) return false;
                receive(state.Tick, channel);
            }
            return IsCurrent();
        }

        /// <summary>
        /// 权威世界和复制游标都已提交后记录；拒绝、导入失败及迟到快照不能改写观测。
        /// 非有限或倒退的本地时间只撤下诊断，不改变权威提交或预测准入。
        /// </summary>
        private void ObserveCommittedTiming(int generation, in GatewayStateSyncSnapshot snapshot,
            double received, bool recoveredBaseline)
        {
            var committed = _timingClock.NowSeconds;
            if (!_operation.IsCurrent(generation)) return;
            var previous = CommittedTiming;
            if (double.IsNaN(received) || double.IsInfinity(received) || received < 0 ||
                double.IsNaN(committed) || double.IsInfinity(committed) || committed < received ||
                previous is { } last && received < last.CommittedSeconds)
            {
                CommittedTiming = null;
                return;
            }
            int? intervalTicks = null;
            double? arrivalInterval = null;
            if (!recoveredBaseline && previous is { } prior && prior.Generation == generation &&
                prior.WorldId == snapshot.WorldId && prior.Stream == snapshot.StateStreamGeneration &&
                prior.UsesFixedBaseline == snapshot.UsesFixedBaseline && snapshot.Frame > prior.Tick)
            {
                intervalTicks = snapshot.Frame - prior.Tick;
                arrivalInterval = received - prior.ReceivedSeconds;
            }
            CommittedTiming = new StateSyncCommitTiming(generation, in snapshot, received, committed,
                intervalTicks, arrivalInterval);
        }

        private static void ValidatePlayerActors(in MobaStateSyncPlayerBaselinePayload baseline,
            in GatewayStateSyncSnapshot snapshot)
        {
            var actors = new Dictionary<int, GatewayStateSyncActorSnapshot>();
            foreach (var actor in snapshot.Actors ?? Array.Empty<GatewayStateSyncActorSnapshot>())
                actors.Add(actor.ActorId, actor);
            foreach (var player in baseline.Players)
                if (player.ActorId != 0 && (!actors.TryGetValue(player.ActorId, out var actor) ||
                    actor.Kind != (int)SpawnEntityKind.Character || actor.Code <= 0 || actor.TeamId != player.TeamId))
                    throw new ArgumentException("Player binding differs from materialized actor projection.");
        }

        private static bool ContainsMovementActor(in GatewayStateSyncSnapshot snapshot, int actorId)
        {
            if (snapshot.Actors == null) return false;
            foreach (var actor in snapshot.Actors)
                if (actor.ActorId == actorId) return true;
            return false;
        }

        private void FinishStateImport(int frame)
        {
            _replication.PendingStateImport = false;
            _context?.SetGameplayInputBlocked(BattleGameplayInputBlockReason.AuthoritativeRecovery, false);
            var recovered = new NetworkSessionRecoverySignal(
                NetworkSessionRecoverySignalKind.Recovered,
                SyncHealthSeverity.Info,
                frame,
                correlationContext: CreateRecoveryCorrelationContext(_operation.Generation),
                detail: "authoritative-baseline-adopted");
            _sessionRecovery.TryReport(in recovered, out _);
        }

        private bool RequireFullStateBaseline()
        {
            var generation = _operation.Generation;
            var binding = _localBinding;
            if (!_operation.IsCurrent(generation)) return false;
            CommittedMovementProof = null;
            CommittedSkillRecovery = null;
            CommittedCueBaseline = null;
            _committedHudState = null;
            _replication.PendingStateImport = true;
            _replication.SnapshotAdmission?.RequireFullBaseline();
            _context?.SetGameplayInputBlocked(BattleGameplayInputBlockReason.AuthoritativeRecovery, true);
            binding?.Suspend();
            return _operation.IsCurrent(generation) && ReferenceEquals(binding, _localBinding);
        }

        private void FailSnapshotApplication(int frame, string reason)
        {
            if (!RequireFullStateBaseline()) return;
            ReportAndExecute(NetworkSessionRecoverySignalKind.SnapshotResyncRequired, SyncHealthSeverity.Error,
                reason, frame);
        }

        internal void HandleReliableEvents(object rawPush)
        {
            if (rawPush is WireReliableBattleEventPush push)
            {
                _reliableEvents.Handle(in push);
            }
        }

        internal void HandleConnectionClosed()
        {
            if (!_replication.IsBuilt) return;
            var generation = _operation.Generation;
            var binding = _localBinding;
            if (!_operation.IsCurrent(generation)) return;
            CommittedMovementProof = null;
            CommittedSkillRecovery = null;
            CommittedCueBaseline = null;
            _committedHudState = null;
            _operation.ConnectionRecoveryPending = true;
            binding?.Suspend();
            if (!_operation.IsCurrent(generation) || !ReferenceEquals(binding, _localBinding)) return;
            Log.Warning(
                "[AuthoritativeStateRecoveryRuntime] Battle connection lost; " +
                "transport recovery is pending.");
            ReportAndExecute(
                NetworkSessionRecoverySignalKind.ConnectionLost,
                SyncHealthSeverity.Warning,
                "battle-connection-closed",
                _replication.SnapshotAdmission?.LastAcceptedFrame ?? 0);
        }

        internal void HandleConnectionEstablished()
        {
            if (!_replication.IsBuilt || !_operation.ConnectionRecoveryPending) return;
            var generation = _operation.Generation;
            if (_localBinding is { NetworkFingerprint: not null } binding &&
                _replication.Transport?.Options.StateSyncInputGeneration != binding.Scope.InputGeneration)
            {
                RetireLocalCast();
                if (!_operation.IsCurrent(generation)) return;
            }
            _operation.ConnectionRecoveryPending = false;
            if (!RequireFullStateBaseline()) return;
            ReportAndExecute(
                NetworkSessionRecoverySignalKind.ConnectionRestored,
                SyncHealthSeverity.Info,
                "battle-connection-established",
                _replication.SnapshotAdmission?.LastAcceptedFrame ?? 0);
            if (!_operation.IsCurrent(generation)) return;
            _worldRecovery.ResetAfterReconnect();
            if (!_operation.IsCurrent(generation)) return;
            _replication.LastServerAckFrame = 0;
            ReportAndExecute(
                NetworkSessionRecoverySignalKind.SnapshotResyncRequired,
                SyncHealthSeverity.Error,
                "connection-re-established",
                _replication.SnapshotAdmission?.LastAcceptedFrame ?? 0);
        }

        internal void HandleAuthenticationFailed(Exception exception)
        {
            if (!_replication.IsBuilt || _transport == null) return;
            var generation = _operation.Generation;
            var binding = _localBinding;
            var transport = _transport;
            if (!_operation.IsCurrent(generation)) return;
            Log.Warning(
                $"[AuthoritativeStateRecoveryRuntime] Authentication failed: {exception?.Message}. " +
                "Disconnecting for transport re-authentication.");
            _operation.ConnectionRecoveryPending = true;
            binding?.Suspend();
            if (!_operation.IsCurrent(generation) || !ReferenceEquals(binding, _localBinding)) return;
            ReportAndExecute(
                NetworkSessionRecoverySignalKind.ConnectionError,
                SyncHealthSeverity.Error,
                "battle-authentication-failed",
                _replication.SnapshotAdmission?.LastAcceptedFrame ?? 0,
                exception);
            if (!_operation.IsCurrent(generation) || !ReferenceEquals(transport, _transport)) return;
            try
            {
                transport.Disconnect();
            }
            catch (Exception disconnectException)
            {
                Log.Exception(
                    disconnectException,
                    "[AuthoritativeStateRecoveryRuntime] Disconnect after authentication failure failed.");
            }
        }

        public void Dispose()
        {
            EndGeneration();
        }

        internal Task StopAsync()
        {
            return EndGenerationAsync();
        }

        internal void HandleReliableTimelineInvalidated(string reason)
        {
            var generation = _operation.Generation;
            if (!_operation.IsCurrent(generation)) return;
            var recoveryWindowId = _reliableEvents.RecoveryWindowId;
            if (_replication.PendingStateImport && recoveryWindowId > 0L &&
                recoveryWindowId == _lastReliableEventResyncWindowId)
            {
                _reliableEventResyncSuppressedCount++;
                return;
            }

            if (!ReportAndExecute(
                NetworkSessionRecoverySignalKind.ReliableEventResyncRequired,
                SyncHealthSeverity.Error,
                reason,
                _replication.SnapshotAdmission?.LastAcceptedFrame ?? 0))
            {
                return;
            }

            /*
             * 完整恢复会建立新的等待窗口，去重标记必须跟随实际执行后的窗口；
             * 去重仅在等待导入期间生效，成功采用新基线后允许下一次真实缺口。
             */
            if (recoveryWindowId > 0L && _operation.IsCurrent(generation))
                _lastReliableEventResyncWindowId = _reliableEvents.RecoveryWindowId;
        }

        private async Task<bool> ExecuteFullStateRecoveryAsync(
            NetworkSessionRecoveryExecutionContext execution,
            System.Threading.CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var generation = _operation.Generation;
            var transport = _transport;
            if (transport == null || !IsCurrentRecoveryDecision(execution.Decision, generation))
            {
                return false;
            }

            if (!RequireFullStateBaseline()) return false;
            _replication.AuthoritativeSnapshotState?.ResetForRecovery();
            _replication.InterpolationController?.Reset();
            _reliableEvents.RequireAuthoritativeBaseline();

            var signal = execution.Decision.Signal;
            var reason = string.IsNullOrWhiteSpace(signal.Detail)
                ? execution.Decision.Reason
                : signal.Detail;
            return await RequestFullStateSyncAsync(
                generation,
                transport,
                reason,
                signal.Frame);
        }

        private async Task<bool> RequestFullStateSyncAsync(
            int generation,
            IBattleRecoveryTransportOperations transport,
            string reason,
            int lastAuthoritativeFrame)
        {
            if (!_operation.IsCurrent(generation) || !ReferenceEquals(transport, _transport)) return false;
            bool accepted;
            try
            {
                accepted = await transport.RequestFullStateSyncAsync(
                    reason,
                    lastAuthoritativeFrame);
            }
            catch (Exception ex)
            {
                if (!_operation.IsCurrent(generation) || !ReferenceEquals(transport, _transport)) return false;
                Log.Exception(
                    ex,
                    $"[AuthoritativeStateRecoveryRuntime] Full-state request failed. " +
                    $"reason={reason} frame={lastAuthoritativeFrame}");
                return false;
            }

            if (!_operation.IsCurrent(generation) || !ReferenceEquals(transport, _transport)) return false;
            if (!accepted)
            {
                Log.Warning(
                    $"[AuthoritativeStateRecoveryRuntime] Full-state request not accepted. " +
                    $"reason={reason} frame={lastAuthoritativeFrame}");
            }

            return accepted;
        }

        private bool ReportAndExecute(
            NetworkSessionRecoverySignalKind kind,
            SyncHealthSeverity severity,
            string detail,
            int frame,
                Exception exception = null)
        {
            var signal = new NetworkSessionRecoverySignal(
                kind,
                severity,
                frame,
                exception,
                CreateRecoveryCorrelationContext(_operation.Generation),
                detail: detail);
            if (!_sessionRecovery.TryReport(in signal, out var decision)) return false;

            if (!_operation.TryReserve(out var token, out var reservation)) return true;

            _ = ExecuteAndCompleteReservationAsync(decision, token, reservation);
            return true;
        }

        private static string CreateRecoveryCorrelationContext(int generation)
        {
            return $"{RecoveryCorrelationPrefix}{generation}";
        }

        private static bool IsCurrentRecoveryDecision(
            NetworkSessionRecoveryDecision decision,
            int generation)
        {
            var correlation = decision.Signal.CorrelationContext;
            if (string.IsNullOrWhiteSpace(correlation) ||
                !correlation.StartsWith(RecoveryCorrelationPrefix, StringComparison.Ordinal))
            {
                return true;
            }

            return string.Equals(
                correlation,
                CreateRecoveryCorrelationContext(generation),
                StringComparison.Ordinal);
        }

        private async Task ExecuteAndCompleteReservationAsync(
            NetworkSessionRecoveryDecision decision,
            System.Threading.CancellationToken token,
            TaskCompletionSource<bool> reservation)
        {
            try
            {
                var result = await _recoveryActions.ExecuteAsync(
                        decision,
                        cancellationToken: token)
                    .ConfigureAwait(false);
                if (result.Status == NetworkSessionRecoveryExecutionStatus.Unhandled)
                {
                    Log.Warning(
                        $"[AuthoritativeStateRecoveryRuntime] Recovery action is not registered. " +
                        $"action={result.Decision.Action} signal={result.Decision.Signal.Kind}");
                }
                else if (result.Status == NetworkSessionRecoveryExecutionStatus.Failed &&
                         result.Exception != null)
                {
                    Log.Exception(
                        result.Exception,
                        $"[AuthoritativeStateRecoveryRuntime] Recovery action failed. " +
                        $"action={result.Decision.Action} signal={result.Decision.Signal.Kind}");
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Log.Exception(
                    exception,
                    "[AuthoritativeStateRecoveryRuntime] Failed to observe recovery action.");
            }
            finally
            {
                reservation.TrySetResult(true);
            }
        }

        /// <summary>
        /// 显式宿主的本次推进资格，不是领域恢复证明或输入确认。
        /// </summary>
        internal enum LocalPredictionAdmissionState
        {
            Unbound, AwaitingFullBaseline, InsufficientCoverage, NotNegotiated, Ready, Retired
        }

        /// <summary>
        /// 本次宿主准入的只读观测；标识始终使用原施法 scope。
        /// </summary>
        internal readonly struct LocalPredictionAdmission
        {
            internal readonly LocalPredictionAdmissionState State;
            internal readonly LocalStateSyncCastScope Scope;
            internal readonly string Reason;

            internal LocalPredictionAdmission(LocalPredictionAdmissionState state, LocalStateSyncCastScope scope, string reason)
            { State = state; Scope = scope; Reason = reason; }
        }

        /// <summary>
        /// 唯一持有本代显式预测资源；输入历史、终结前缀和世界时钟仍归原会话。
        /// 清理先摘除引用，各资源至多处理一次，异常不会跳过其余资源。
        /// </summary>
        internal sealed class LocalPredictionBinding
        {
            private bool _retired;
            private Func<bool> _hasBaseline, _hasPrediction;
            private readonly bool _requiresNegotiation;
            internal readonly LocalStateSyncCastScope Scope;
            internal ILocalStateSyncCastSession Session { get; private set; }
            internal Func<int, (SkillInputEvent? Press, (long Sequence, float Dx, float Dz)? Move)> ReadInput { get; private set; }
            internal Action UnbindInput, UnbindDamage;
            internal LocalStateSyncConfirmedDamageDelivery ConfirmedDamage;
            internal StateSyncPredictionPresentation Presentation;
            internal LocalRosterAdmission RosterAdmission;
            internal LocalStateSyncPredictionClock Clock;
            internal GatewayClockSynchronizer RoundTripSource;
            internal Task PendingRetirement { get; private set; } = Task.CompletedTask;
            internal double ClockBoundSeconds;
            internal Exception NetworkInputFailure;
            internal Action<LocalStateSyncCastScope> RebindNetworkHud;
            internal Action RenewProducer;
            internal LocalStateSyncCastScope? ReplacementTarget;
            internal bool RecoveringProducer => ReplacementTarget.HasValue ||
                NetworkInputFailure is StateSyncNetworkBattleInput.InputGapException;
            internal Guid AwaitingProducer;
            internal Func<int, long, IReadOnlyList<LocalStateSyncTickCommand>> ReadNetworkInput;
            internal Func<long, bool> CanPlaceStartLast;
            internal long LastAdvancedSequence;
            internal Action<LocalStateSyncTickInputs> SendNetworkInput;
            internal Action<bool> CaptureNetworkInput;
            /* 仅保存最近一次非空批次的消费点事实，不保留命令或参与准入。 */
            internal (int Tick, long Sequence, int Count, bool AuthorityOnly, bool HadPrediction,
                bool CommandBarrier, LocalStateSyncPredictionClock.Decision Clock,
                LocalStateSyncPredictionClock.Timing? Budget)? LastNetworkInput;
            internal LocalStateSyncPredictionClock.Timing? LastNetworkBudget;
            /* 最近一次网络候选交付的纯值诊断；计时不包括此前权威导入及之后的表现处理。 */
            internal (long SnapshotId, int Tick, double StartedSeconds, double CompletedSeconds,
                long Decode, long Adopt, long Total, long AllocatedBytes, int Gc0, int Gc1, int Gc2,
                LocalStateSyncCastResult? Result)? LastNetworkRecovery;
            internal string NetworkFingerprint { get; private set; }
            internal int FirstSlot { get; private set; }
            internal int SecondSlot { get; private set; }

            internal LocalPredictionBinding(in LocalStateSyncCastScope scope, ILocalStateSyncCastSession session,
                Func<bool> hasBaseline, Func<bool> hasPrediction, bool requiresNegotiation)
            {
                Scope = scope;
                Session = session ?? throw new ArgumentNullException(nameof(session));
                _hasBaseline = hasBaseline;
                _hasPrediction = hasPrediction;
                _requiresNegotiation = requiresNegotiation;
            }

            internal void BindInput(Func<int, (SkillInputEvent? Press, (long Sequence, float Dx, float Dz)? Move)> read)
            {
                if (_retired || ReadInput != null) throw new InvalidOperationException("绑定已退役或已有输入源。");
                ReadInput = read ?? throw new ArgumentNullException(nameof(read));
            }

            internal void Negotiate(string fingerprint, int firstSlot, int secondSlot)
            {
                if (_retired) throw new InvalidOperationException("退役绑定不能重新协商。");
                NetworkFingerprint = fingerprint;
                FirstSlot = firstSlot;
                SecondSlot = secondSlot;
            }

            internal LocalPredictionAdmission Observe(bool current, bool awaitingFullBaseline, bool inputAllowed)
            {
                var state = _retired || !current ? LocalPredictionAdmissionState.Retired :
                    awaitingFullBaseline || !_hasBaseline() ? LocalPredictionAdmissionState.AwaitingFullBaseline :
                    _requiresNegotiation && NetworkFingerprint == null ? LocalPredictionAdmissionState.NotNegotiated :
                    !_hasPrediction() ? LocalPredictionAdmissionState.InsufficientCoverage :
                    ReadInput == null || !inputAllowed ? LocalPredictionAdmissionState.Unbound : LocalPredictionAdmissionState.Ready;
                var reason = state switch
                {
                    LocalPredictionAdmissionState.Retired => "binding-or-generation-retired",
                    LocalPredictionAdmissionState.AwaitingFullBaseline => "trusted-full-baseline-required",
                    LocalPredictionAdmissionState.NotNegotiated => "network-skill-recovery-not-bound",
                    LocalPredictionAdmissionState.InsufficientCoverage => "prediction-unavailable-check-session-recovery-failure",
                    LocalPredictionAdmissionState.Ready => "ready",
                    _ => ReadInput == null ? "input-not-bound" : "gameplay-input-blocked"
                };
                return new LocalPredictionAdmission(state, Scope, reason);
            }

            internal void Suspend()
            {
                if (!_retired) Session?.Suspend();
            }

            internal Exception Retire()
            {
                if (_retired) return null;
                _retired = true;
                var session = Session;
                var input = UnbindInput;
                var damage = UnbindDamage;
                var roundTrip = RoundTripSource;
                RoundTripSource = null;
                Session = null;
                ReadInput = null;
                UnbindInput = UnbindDamage = null;
                ConfirmedDamage = null;
                Presentation = null;
                RosterAdmission = null;
                Clock = null;
                NetworkInputFailure = null;
                RebindNetworkHud = null;
                RenewProducer = null;
                ReplacementTarget = null;
                AwaitingProducer = Guid.Empty;
                ReadNetworkInput = null;
                CanPlaceStartLast = null;
                LastAdvancedSequence = 0;
                SendNetworkInput = null;
                CaptureNetworkInput = null;
                LastNetworkInput = null;
                LastNetworkRecovery = null;
                LastNetworkBudget = null;
                NetworkFingerprint = null;
                _hasBaseline = _hasPrediction = null;
                Exception failure = null;
                Cleanup(() =>
                {
                    if (roundTrip == null) return;
                    PendingRetirement = roundTrip.StopWorkAsync();
                    roundTrip.ClearEstimate();
                }, ref failure);
                Cleanup(input, ref failure);
                Cleanup(damage, ref failure);
                Cleanup(session.Dispose, ref failure);
                return failure;
            }

            internal static void Cleanup(Action cleanup, ref Exception failure)
            {
                try { cleanup?.Invoke(); }
                catch (Exception exception) { AddFailure(ref failure, exception); }
            }

            internal static void AddFailure(ref Exception failure, Exception next) =>
                failure = failure == null ? next : new AggregateException(failure, next);
        }

        private Task _pendingTeardown = Task.CompletedTask;

        private void EndGeneration()
        {
            _ = ObserveEndGenerationAsync(EndGenerationAsync());
        }

        private static async Task ObserveEndGenerationAsync(Task completion)
        {
            try { await completion.ConfigureAwait(false); }
            catch (Exception exception)
            {
                Log.Exception(exception,
                    "[AuthoritativeStateRecoveryRuntime] Recovery teardown failed.");
            }
        }

        private Task EndGenerationAsync()
        {
            /*
             * 先预留本次等待并摘除宿主引用，再执行任何可重入的清理。
             * 回调开始新绑定后，本次剩余工作只操作已捕获的旧资源。
             */
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var teardown = Task.WhenAll(_pendingTeardown, completion.Task);
            _pendingTeardown = teardown;
            var binding = DetachLocalBinding();
            CommittedMovementProof = null;
            CommittedSkillRecovery = null;
            CommittedCueBaseline = null;
            _committedHudState = null;
            CommittedTiming = null;
            _usesMovementProof = false;
            var context = _context;
            var interpolationGeneration = _remoteInterpolationGeneration;
            context?.ClearCommittedHudInitialization(_committedHudOwner);
            _committedHudOwner = null;
            _transport = null;
            _context = null;
            _remoteInterpolationGeneration = 0;
            _firstFrameReceived = null;
            _sessionRecovery.Reset();

            Exception cleanupFailure = null;
            Task pendingExecution = Task.CompletedTask;
            var wasDetaching = _detachingGeneration;
            _detachingGeneration = true;
            try
            {
                LocalPredictionBinding.Cleanup(() => pendingExecution = _operation.EndAsync(), ref cleanupFailure);
                LocalPredictionBinding.Cleanup(_reliableEvents.Dispose, ref cleanupFailure);
                LocalPredictionBinding.Cleanup(() =>
                {
                    if (interpolationGeneration != 0) context?.EndRemoteInterpolation(interpolationGeneration);
                }, ref cleanupFailure);
            }
            finally { _detachingGeneration = wasDetaching; }
            var bindingFailure = binding?.Retire();
            if (bindingFailure != null) LocalPredictionBinding.AddFailure(ref cleanupFailure, bindingFailure);
            if (binding != null) pendingExecution = Task.WhenAll(pendingExecution, binding.PendingRetirement);
            _ = CompleteTeardownAsync(completion, pendingExecution, cleanupFailure);
            return teardown;
        }

        private static async Task CompleteTeardownAsync(TaskCompletionSource<bool> completion,
            Task pendingExecution, Exception cleanupFailure)
        {
            try
            {
                await CompleteEndGenerationAsync(pendingExecution, cleanupFailure).ConfigureAwait(false);
                completion.TrySetResult(true);
            }
            catch (Exception failure) { completion.TrySetException(failure); }
        }

        private static async Task CompleteEndGenerationAsync(
            Task pendingExecution,
            Exception cleanupFailure)
        {
            Exception pendingFailure = null;
            try
            {
                await (pendingExecution ?? Task.CompletedTask).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                pendingFailure = exception;
            }

            if (cleanupFailure != null && pendingFailure != null)
            {
                throw new AggregateException(cleanupFailure, pendingFailure);
            }

            if (cleanupFailure != null) throw cleanupFailure;
            if (pendingFailure != null) throw pendingFailure;
        }

    }

    internal sealed class RecoveryGenerationOperation
    {
        private readonly object _gate = new object();
        private System.Threading.CancellationTokenSource _cancellation;
        private Task _pending = Task.CompletedTask;
        private int _generation;
        private bool _connectionRecoveryPending;

        public int Generation { get { lock (_gate) return _generation; } }
        public Task PendingExecution { get { lock (_gate) return _pending; } }
        public bool ConnectionRecoveryPending
        {
            get { lock (_gate) return _connectionRecoveryPending; }
            set { lock (_gate) _connectionRecoveryPending = value; }
        }

        public void Begin()
        {
            lock (_gate)
            {
                if (_cancellation != null)
                    throw new InvalidOperationException("Recovery generation is already active.");
                _cancellation = new System.Threading.CancellationTokenSource();
            }
        }

        public bool IsCurrent(int generation)
        {
            lock (_gate) return _cancellation != null && _generation == generation;
        }

        public bool TryReserve(out System.Threading.CancellationToken token,
            out TaskCompletionSource<bool> reservation)
        {
            lock (_gate)
            {
                if (_cancellation == null)
                {
                    token = default;
                    reservation = null;
                    return false;
                }

                token = _cancellation.Token;
                reservation = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _pending = Task.WhenAll(_pending, reservation.Task);
                return true;
            }
        }

        public Task EndAsync()
        {
            System.Threading.CancellationTokenSource cancellation;
            Task pending;
            lock (_gate)
            {
                _generation++;
                cancellation = _cancellation;
                _cancellation = null;
                pending = _pending;
                _pending = Task.CompletedTask;
                _connectionRecoveryPending = false;
            }

            Exception cancellationFailure = null;
            try
            {
                if (cancellation != null && !cancellation.IsCancellationRequested) cancellation.Cancel();
            }
            catch (Exception failure) { cancellationFailure = failure; }
            return CompleteAsync(pending, cancellation, cancellationFailure);
        }

        private static async Task CompleteAsync(Task pending,
            System.Threading.CancellationTokenSource cancellation, Exception cancellationFailure)
        {
            try
            {
                Exception pendingFailure = null;
                try { await pending.ConfigureAwait(false); }
                catch (Exception failure) { pendingFailure = failure; }
                if (cancellationFailure != null && pendingFailure != null)
                    throw new AggregateException(cancellationFailure, pendingFailure);
                if (cancellationFailure != null) throw cancellationFailure;
                if (pendingFailure != null) throw pendingFailure;
            }
            finally { cancellation?.Dispose(); }
        }
    }
}

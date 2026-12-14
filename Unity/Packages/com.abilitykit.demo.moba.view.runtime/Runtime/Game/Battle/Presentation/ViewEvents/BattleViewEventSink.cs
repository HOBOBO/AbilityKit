using AbilityKit.Ability.Host;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Effect;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Hierarchy;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow.Battle.View;
using AbilityKit.Protocol.Moba;
using AbilityKit.Demo.Moba.Share;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    public sealed class BattleViewEventSink : IBattleViewEventSink
    {
        public void OnShieldStateSnapshot(in FrameSnapshotData snapshot) { }
        private readonly BattleContext _context;
        private readonly BattleViewBinder _binder;
        private readonly BattleAreaViewEventHandler _areaEvents;
        private readonly BattleDamageViewEventHandler _damageEvents;
        private readonly BattleProjectileViewEventHandler _projectileEvents;
        private readonly BattleViewPoolStatsOverlay _poolStatsOverlay;
        private readonly BattleProjectilePoolStatsProvider _projectileStatsProvider;
        private readonly BattleSummonViewEventHandler _summonEvents;
        private readonly BattleActorDeathViewEventHandler _deathEvents;
        private readonly BattleActorRespawnViewEventHandler _respawnEvents;
        private readonly BattlePresentationCueViewEventHandler _presentationCues;
        private readonly BattleViewDirtyEntityRefresher _dirtyViews;
        private readonly bool _presentDamageTriggers;
        private readonly bool _presentDamageSnapshots;
        private bool _usesConfirmedStateSyncDamage;
        private long _projectileRollbackCount;

        public BattleViewEventSink(
            BattleContext ctx,
            IBattleEntityQuery query,
            BattleViewBinder binder,
            BattleVfxManager vfx,
            EC.IEntity vfxNode,
            BattleFloatingTextSystem floatingTexts,
            BattleAreaViewSystem areaViews,
            BattleViewResourceProvider resources = null)
            : this(ctx, query, binder, vfx, in vfxNode, floatingTexts, areaViews, resources, null, null)
        {
        }

        internal BattleViewEventSink(
            BattleContext ctx,
            IBattleEntityQuery query,
            BattleViewBinder binder,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode,
            BattleFloatingTextSystem floatingTexts,
            BattleAreaViewSystem areaViews,
            BattleViewResourceProvider resources,
            BattleViewEventSinkHandlerFactory handlers,
            BattleViewHierarchyManager hierarchy)
        {
            handlers ??= new BattleViewEventSinkHandlerFactory();

            _context = ctx;
            _binder = binder;
            _areaEvents = handlers.CreateAreaEvents(ctx, query, binder, areaViews);
            _damageEvents = handlers.CreateDamageEvents(ctx, query, in vfxNode, floatingTexts);
            _projectileEvents = handlers.CreateProjectileEvents(ctx, query, vfx, in vfxNode, resources, hierarchy);
            _poolStatsOverlay = hierarchy?.Root != null
                ? hierarchy.Root.GetComponent<BattleViewPoolStatsOverlay>()
                : null;
            if (_poolStatsOverlay != null && _projectileEvents?.PoolForStats != null)
            {
                _projectileStatsProvider = new BattleProjectilePoolStatsProvider(_projectileEvents.PoolForStats);
                _poolStatsOverlay.RegisterProvider(_projectileStatsProvider);
            }
            _summonEvents = handlers.CreateSummonEvents(query, vfx, in vfxNode, resources);
            _deathEvents = handlers.CreateDeathEvents(query, vfx, in vfxNode);
            _respawnEvents = handlers.CreateRespawnEvents(query, vfx, in vfxNode);
            _presentationCues = handlers.CreatePresentationCues(ctx, query, vfx, in vfxNode);
            _presentationCues.DriveProjectileFlights = ctx != null && binder != null;
            _projectileEvents.FlightCues = _presentationCues;
            _dirtyViews = handlers.CreateDirtyViews(ctx, ctx, query, binder);
            var sourceMode = ctx != null
                ? ctx.Plan.Sync.ViewEventSourceMode
                : BattleViewEventSourceMode.SnapshotOnly;
            _presentDamageTriggers = BattleDamagePresentationSourcePolicy.ShouldPresentTrigger(
                sourceMode, ctx?.Plan.UsesStateSyncAuthority == true);
            _presentDamageSnapshots = BattleDamagePresentationSourcePolicy.ShouldPresentSnapshot(sourceMode);
            _projectileRollbackCount = ResolveRollbackCount();
        }

        public void OnDamageResult(in DamageResult result)
        {
            if (_presentDamageTriggers && !_usesConfirmedStateSyncDamage)
            {
                _damageEvents.HandleDamageResult(result);
            }
        }

        public void OnProjectileHit(in ProjectileHitEvent evt)
        {
            ObserveProjectileRollbackGeneration();
            _projectileEvents.HandleTriggerHit(in evt);
        }

        public void OnSummonEvent(string eventId, in DemoMobaSummonEventPayload payload)
        {
            _summonEvents?.Handle(eventId, in payload);
        }

        public void OnEnterGameSnapshot(ISnapshotEnvelope packet, BattleEnterGameSnapshot res)
        {
            _projectileEvents?.Clear();
            _areaEvents?.Clear();
            RefreshPresentationState();
            _dirtyViews.Refresh();
        }

        public void OnActorTransformSnapshot(ISnapshotEnvelope packet, ActorTransformData[] entries)
        {
            _dirtyViews.Refresh();
        }

        public void OnProjectileEventSnapshot(ISnapshotEnvelope packet, ProjectileEventData[] entries)
        {
            ObserveProjectileRollbackGeneration();
            _projectileEvents.HandleSnapshot(entries, packet is FramePacket frame ? frame.Frame.Value : 0);
        }

        public void OnAreaEventSnapshot(ISnapshotEnvelope packet, AreaEventData[] entries)
        {
            _areaEvents.HandleSnapshot(entries);
        }

        public void OnDamageEventSnapshot(ISnapshotEnvelope packet, DamageEventData[] entries)
        {
            if (_presentDamageSnapshots && !_usesConfirmedStateSyncDamage)
            {
                _damageEvents.HandleSnapshot(entries);
            }
        }

        /// <summary>
        /// 本地确认事件流独占该视图的浮字入口，防止快照和预测回调二次呈现。
        /// </summary>
        internal void SetConfirmedStateSyncDamage(bool enabled) => _usesConfirmedStateSyncDamage = enabled;

        /// <summary>
        /// 只渲染已通过会话和角色生命周期校验的事件。
        /// </summary>
        internal void OnConfirmedStateSyncDamage(DamageEventData damage)
        {
            if (_usesConfirmedStateSyncDamage) _damageEvents.HandleConfirmed(in damage);
        }

        /// <summary>
        /// 应用 Cue 批次，先同步表现侧的回滚代际，再进行去重与对账。
        /// </summary>
        public void ApplyPresentationCues(PresentationCueData[] entries, int snapshotFrame)
        {
            ObserveProjectileRollbackGeneration();
            _presentationCues.HandleSnapshot(entries, _projectileEvents, snapshotFrame);
        }

        /// <summary>
        /// Rebinds persistent Cue views from the authoritative active-state baseline.
        /// The next snapshot collection carries the replay; deltas remain unchanged.
        /// </summary>
        public bool RefreshPresentationState()
        {
            _presentationCues.ResetForAuthoritativeBaseline();
            if (_context == null || !_context.TryGetRuntimeWorld(out var world) || world?.Services == null ||
                !world.Services.TryResolve(out MobaSnapshotRouter router) || router == null ||
                !router.RequestActiveBaseline())
                return false;

            return true;
        }

        /// <summary>
        /// Per-frame tick for active projectile shell position updates.
        /// </summary>
        public void Tick()
        {
            ObserveProjectileRollbackGeneration();
            _projectileEvents?.Tick();
            if (_presentationCues.DriveProjectileFlights)
            {
                var tickRate = _context.Plan.World.TickRate;
                var tickSeconds = 1d / (tickRate > 0 ? tickRate : 30);
                var renderTime = _binder.InterpolationEnabled ? _binder.RenderTime : _context.LastFrame * tickSeconds;
                _presentationCues.TickProjectileFlights(renderTime, tickSeconds);
            }
        }

        /// <summary>
        /// Releases all transient state owned by event handlers. Safe to call repeatedly.
        /// </summary>
        public void Clear()
        {
            _poolStatsOverlay?.UnregisterProvider(_projectileStatsProvider);
            _projectileEvents?.Clear();
            _projectileEvents?.ClearPool();
            _presentationCues?.Clear();
            _projectileRollbackCount = ResolveRollbackCount();
        }

        private long ResolveRollbackCount()
        {
            var count = _context?.PredictionStats?.TotalRollbackCount ?? 0L;
            return count > 0L ? count : 0L;
        }

        private void ObserveProjectileRollbackGeneration()
        {
            var rollbackCount = ResolveRollbackCount();
            if (rollbackCount == _projectileRollbackCount) return;
            _projectileRollbackCount = rollbackCount;
            _projectileEvents?.ResetCompletedProjectilesForReplay();
            _presentationCues?.ResetPendingFlightImpacts();
        }
    }

    /// <summary>
    /// Subset of <see cref="AbilityKit.Demo.Moba.Events.Summon.SummonEventPayload"/>
    /// that is accessible from the view layer without a direct dependency on the runtime assembly.
    /// </summary>
    public readonly struct DemoMobaSummonEventPayload
    {
        public readonly int SummonActorId;
        public readonly int SummonId;
        public readonly int OwnerActorId;
        public readonly int RootOwnerActorId;
        public readonly int Reason;

        public DemoMobaSummonEventPayload(int summonActorId, int summonId, int ownerActorId, int rootOwnerActorId, int reason)
        {
            SummonActorId = summonActorId;
            SummonId = summonId;
            OwnerActorId = ownerActorId;
            RootOwnerActorId = rootOwnerActorId;
            Reason = reason;
        }
    }

    internal sealed class BattleViewEventSinkHandlerFactory
    {
        public BattleAreaViewEventHandler CreateAreaEvents(
            BattleContext ctx,
            IBattleEntityQuery query,
            BattleViewBinder binder,
            BattleAreaViewSystem areaViews)
        {
            return new BattleAreaViewEventHandler(ctx?.EntityWorld, query, binder, areaViews);
        }

        public BattleDamageViewEventHandler CreateDamageEvents(
            BattleContext ctx,
            IBattleEntityQuery query,
            in EC.IEntity vfxNode,
            BattleFloatingTextSystem floatingTexts)
        {
            return new BattleDamageViewEventHandler(ctx?.EntityWorld, query, in vfxNode, floatingTexts);
        }

        public BattleProjectileViewEventHandler CreateProjectileEvents(
            BattleContext ctx,
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode,
            BattleViewResourceProvider resources,
            BattleViewHierarchyManager hierarchy = null)
        {
            var shellPool = new BattleProjectileShellPool(
                factory: templateId => resources?.CreateProjectileShell(actorId: 0, projectileTemplateId: templateId),
                capacityPerTemplate: 8,
                hierarchy: hierarchy);
            return new BattleProjectileViewEventHandler(ctx?.EntityWorld, query, vfx, in vfxNode, resources, shellPool, null, hierarchy);
        }

        public BattleSummonViewEventHandler CreateSummonEvents(
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode,
            BattleViewResourceProvider resources = null)
        {
            return new BattleSummonViewEventHandler(query, vfx, in vfxNode,
                configs: resources?.GetOrLoadConfigs());
        }

        public BattleActorDeathViewEventHandler CreateDeathEvents(
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode)
        {
            return new BattleActorDeathViewEventHandler(query, vfx, in vfxNode);
        }

        public BattleActorRespawnViewEventHandler CreateRespawnEvents(
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode)
        {
            return new BattleActorRespawnViewEventHandler(query, vfx, in vfxNode);
        }

        public BattlePresentationCueViewEventHandler CreatePresentationCues(
            BattleContext ctx,
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode)
        {
            return new BattlePresentationCueViewEventHandler(ctx?.EntityWorld, query, vfx, in vfxNode);
        }

        public BattleViewDirtyEntityRefresher CreateDirtyViews(
            IBattleRuntimeContext runtimeContext,
            IBattleEntityContext entityContext,
            IBattleEntityQuery query,
            BattleViewBinder binder)
        {
            return new BattleViewDirtyEntityRefresher(
                runtimeContext,
                entityContext,
                query,
                binder,
                operation: null);
        }
    }
}

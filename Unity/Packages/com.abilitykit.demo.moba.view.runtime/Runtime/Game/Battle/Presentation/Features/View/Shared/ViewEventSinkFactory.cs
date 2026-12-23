using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Hierarchy;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow.Battle.View;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow
{
    internal sealed class ViewEventSinkFactory
    {
        public IBattleViewEventSink Create(IViewFeatureRuntime runtime)
        {
            if (runtime == null) return null;

            var sink = new BattleViewEventSink(
                runtime.Context,
                runtime.Query,
                runtime.Binder,
                runtime.Vfx,
                runtime.VfxNode,
                runtime.FloatingTexts,
                runtime.AreaViews,
                runtime.Resources,
                hierarchy: runtime.Hierarchy);
            sink.RefreshPresentationState();
            return sink;
        }
    }

    /// <summary>
    /// ?????????????????????????????? Cue ??????
    /// </summary>
    internal readonly struct BattleViewEventHandlers
    {
        internal readonly BattleAreaViewEventHandler Areas;
        internal readonly BattleDamageViewEventHandler Damage;
        internal readonly BattleProjectileViewEventHandler Projectiles;
        internal readonly BattleSummonViewEventHandler Summons;
        internal readonly BattlePresentationCueViewEventHandler Cues;
        internal readonly BattleViewDirtyEntityRefresher DirtyViews;

        internal BattleViewEventHandlers(
            BattleContext context,
            IBattleEntityQuery query,
            BattleViewBinder binder,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode,
            BattleFloatingTextSystem floatingTexts,
            BattleAreaViewSystem areaViews,
            BattleViewResourceProvider resources,
            BattleViewHierarchyManager hierarchy)
        {
            var world = context?.EntityWorld;
            Areas = new BattleAreaViewEventHandler(world, query, binder, areaViews);
            Damage = new BattleDamageViewEventHandler(world, query, in vfxNode, floatingTexts);
            var shellPool = new BattleProjectileShellPool(
                factory: templateId => resources?.CreateProjectileShell(actorId: 0, projectileTemplateId: templateId),
                capacityPerTemplate: 8,
                hierarchy: hierarchy);
            Projectiles = new BattleProjectileViewEventHandler(world, query, vfx, in vfxNode,
                resources, shellPool, null, hierarchy);
            Summons = new BattleSummonViewEventHandler(query, vfx, in vfxNode, configs: resources?.GetOrLoadConfigs());
            Cues = new BattlePresentationCueViewEventHandler(world, query, vfx, in vfxNode)
            {
                DriveProjectileFlights = context != null && binder != null,
            };
            Projectiles.FlightCues = Cues;
            DirtyViews = new BattleViewDirtyEntityRefresher(context, context, query, binder, operation: null);
        }
    }
}

using System;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Logging;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Demo.Moba.Runtime.Application.Systems.Projectile
{
    [MobaTriggerEvent(ProjectileTriggering.Events.Spawn, typeof(ProjectileSpawnEvent), BindingMember = nameof(ProjectileTriggering.Events.Spawn), Publication = MobaTriggerPublication.TypedOnly)]
    [MobaTriggerEvent(ProjectileTriggering.Events.Tick, typeof(ProjectileTickEvent), BindingMember = nameof(ProjectileTriggering.Events.Tick), Publication = MobaTriggerPublication.TypedOnly)]
    [MobaTriggerEvent(ProjectileTriggering.Events.Exit, typeof(ProjectileExitEvent), BindingMember = nameof(ProjectileTriggering.Events.Exit), Publication = MobaTriggerPublication.TypedOnly)]
    [MobaTriggerEvent(ProjectileTriggering.Events.Hit, typeof(ProjectileHitEvent), BindingMember = nameof(ProjectileTriggering.Events.Hit), Publication = MobaTriggerPublication.TypedOnly)]
    internal static partial class MobaProjectileStageTriggerExecutor
    {
        public static void ExecuteSpawn(MobaProjectileSyncSystem sys, in ProjectileSpawnEvent evt)
        {
            Publish(sys, Bound.Spawn, in evt);
            sys.StageTriggers?.ExecuteProjectileSpawn(evt);
        }

        public static void ExecuteTick(MobaProjectileSyncSystem sys, in ProjectileTickEvent evt)
        {
            Publish(sys, Bound.Tick, in evt);
            sys.StageTriggers?.ExecuteProjectileTick(evt);
        }

        public static void ExecuteExit(MobaProjectileSyncSystem sys, in ProjectileExitEvent evt)
        {
            Publish(sys, Bound.Exit, in evt);
            sys.StageTriggers?.ExecuteProjectileExit(evt);
        }

        public static void ExecuteHit(MobaProjectileSyncSystem sys, in ProjectileHitEvent evt, int hitActorId)
        {
            Publish(sys, Bound.Hit, in evt);
            sys.StageTriggers?.ExecuteProjectileHit(evt, hitActorId);
        }

        private static void Publish<T>(MobaProjectileSyncSystem sys, MobaBoundTriggerEvent<T> triggerEvent, in T evt)
        {
            var eventBus = sys.EventBus;
            if (eventBus == null) return;

            try
            {
                triggerEvent.PublishTyped(eventBus, in evt);
            }
            catch (Exception ex)
            {
                Log.Exception(ex, $"[MobaProjectileStageTriggerExecutor] Publish projectile event failed. eventId={triggerEvent.Name}");
                throw;
            }
        }
    }
}

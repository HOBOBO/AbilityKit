using System;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Logging;
using AbilityKit.Demo.Moba.Services;

namespace AbilityKit.Demo.Moba.Runtime.Application.Systems.Projectile
{
    internal static class MobaProjectileStageTriggerExecutor
    {
        private static readonly MobaBoundTriggerEvent<ProjectileSpawnEvent> Spawn = new(ProjectileTriggering.Events.Spawn);
        private static readonly MobaBoundTriggerEvent<ProjectileTickEvent> Tick = new(ProjectileTriggering.Events.Tick);
        private static readonly MobaBoundTriggerEvent<ProjectileExitEvent> Exit = new(ProjectileTriggering.Events.Exit);
        private static readonly MobaBoundTriggerEvent<ProjectileHitEvent> Hit = new(ProjectileTriggering.Events.Hit);

        public static void ExecuteSpawn(MobaProjectileSyncSystem sys, in ProjectileSpawnEvent evt)
        {
            Publish(sys, Spawn, in evt);
            sys.StageTriggers?.ExecuteProjectileSpawn(evt);
        }

        public static void ExecuteTick(MobaProjectileSyncSystem sys, in ProjectileTickEvent evt)
        {
            Publish(sys, Tick, in evt);
            sys.StageTriggers?.ExecuteProjectileTick(evt);
        }

        public static void ExecuteExit(MobaProjectileSyncSystem sys, in ProjectileExitEvent evt)
        {
            Publish(sys, Exit, in evt);
            sys.StageTriggers?.ExecuteProjectileExit(evt);
        }

        public static void ExecuteHit(MobaProjectileSyncSystem sys, in ProjectileHitEvent evt, int hitActorId)
        {
            Publish(sys, Hit, in evt);
            sys.StageTriggers?.ExecuteProjectileHit(evt, hitActorId);
        }

        private static void Publish<T>(MobaProjectileSyncSystem sys, MobaBoundTriggerEvent<T> triggerEvent, in T evt)
        {
            var eventBus = sys.EventBus;
            if (eventBus == null) return;

            try
            {
                eventBus.Publish(triggerEvent.Key, in evt);
            }
            catch (Exception ex)
            {
                Log.Exception(ex, $"[MobaProjectileStageTriggerExecutor] Publish projectile event failed. eventId={triggerEvent.Name}");
                throw;
            }
        }
    }
}

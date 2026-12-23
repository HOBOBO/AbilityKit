using System.Collections.Generic;
using AbilityKit.Core.Logging;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Protocol.Moba;
using AbilityKit.World.ECS;
using UnityEngine;
using BattleNetId = AbilityKit.Game.Battle.Entity.BattleNetId;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 快照适配及表现实体基础操作；生命周期准入、字段覆盖和退场通知由调用方决定。
    /// </summary>
    internal static class BattleSnapshotEntityApplier
    {
        public static void ApplyStateHash(BattleContext ctx, StateHashData payload)
        {
            if (ctx == null) return;

            var node = ctx.EntityNode;
            if (!node.IsValid) return;

            var comp = node.TryGetRef(out BattleStateHashSnapshotComponent existing) ? existing : null;
            if (comp == null)
            {
                comp = new BattleStateHashSnapshotComponent();
                node.WithRef(comp);
            }

            comp.Version = payload.Version;
            comp.Frame = payload.FrameIndex;
            comp.Hash = payload.StateHash;
        }

        public static void ApplyCharacterActions(BattleContext ctx, CharacterActionData[] entries)
        {
            if (ctx == null || entries == null) return;
            ctx.ApplyCharacterActions(entries);
            if (ctx.EntityWorld == null || ctx.EntityLookup == null) return;
            var dirty = GetDirtyEntities(ctx, entries.Length);
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (ctx.GetActorEntityVersion(entry.ActorId) != entry.EntityVersion) continue;
                if (ctx.EntityLookup.TryResolve(ctx.EntityWorld, new BattleNetId(entry.ActorId), out var entity))
                    dirty.Add(entity.Id);
            }
        }

        public static void ApplyTransform(
            BattleContext ctx,
            ActorTransformData[] entries,
            string logContext = null)
        {
            if (ctx == null) return;

            var world = ctx.EntityWorld;
            var lookup = ctx.EntityLookup;
            if (world == null || lookup == null || ctx.EntityFactory == null)
            {
                LogMissingEntityRuntime(logContext, "ApplyTransform");
                return;
            }

            if (entries == null || entries.Length == 0) return;

            var snapshots = ctx.FrameSnapshots;
            var generation = ctx.SnapshotRoutingGeneration;
            bool IsCurrent() => ctx.IsCurrentSnapshotRouting(generation, snapshots) &&
                ReferenceEquals(ctx.EntityWorld, world) && ReferenceEquals(ctx.EntityLookup, lookup);

            for (int i = 0; i < entries.Length; i++)
            {
                if (!IsCurrent()) return;
                var entry = entries[i];
                var netId = new BattleNetId(entry.ActorId);

                if (!lookup.TryResolve(world, netId, out var entity))
                {
                    continue;
                }

                if (!entity.TryGetRef(out BattleTransformComponent transform) || transform == null)
                {
                    transform = new BattleTransformComponent();
                    entity.WithRef(transform);
                    if (!IsCurrent() || !entity.IsValid) return;
                }

                ApplyPose(ctx, entity, transform, new Vector3(entry.PositionX, entry.PositionY, entry.PositionZ),
                    ResolveForward(entry.ForwardX, entry.ForwardY, entry.ForwardZ, transform.Forward));
                if (entry.HasScale) transform.Scale = ResolveScale(entry.Scale, transform.Scale);
            }
        }

        public static void ApplySpawn(
            BattleContext ctx,
            ActorSpawnData[] entries,
            bool updateExisting = true,
            string logContext = null)
        {
            if (ctx == null) return;

            var world = ctx.EntityWorld;
            var lookup = ctx.EntityLookup;
            var factory = ctx.EntityFactory;
            if (world == null || lookup == null || factory == null)
            {
                LogMissingEntityRuntime(logContext, "ApplySpawn");
                return;
            }

            if (entries == null || entries.Length == 0) return;

            var snapshots = ctx.FrameSnapshots;
            var generation = ctx.SnapshotRoutingGeneration;
            bool IsCurrent() => ctx.IsCurrentSnapshotRouting(generation, snapshots) &&
                ReferenceEquals(ctx.EntityWorld, world) && ReferenceEquals(ctx.EntityLookup, lookup) &&
                ReferenceEquals(ctx.EntityFactory, factory);

            for (int i = 0; i < entries.Length; i++)
            {
                if (!IsCurrent()) return;
                var entry = entries[i];
                if (entry.ActorId <= 0) continue;
                ctx.ObserveActorSpawnIdentity(entry.ActorId, entry.EntityVersion);

                var netId = new BattleNetId(entry.ActorId);
                if (!lookup.TryResolve(world, netId, out var entity))
                {
                    entity = CreateActor(factory, netId, entry.Kind, entry.EntityCode, entry.OwnerActorId);
                }
                else if (!updateExisting)
                {
                    continue;
                }
                else
                {
                    UpdateExistingSpawnEntity(entity, entry);
                }

                if (!IsCurrent() || !entity.IsValid) return;
                if (!entity.TryGetRef(out BattleTransformComponent transform) || transform == null)
                {
                    transform = new BattleTransformComponent();
                    entity.WithRef(transform);
                    if (!IsCurrent() || !entity.IsValid) return;
                }

                ApplyPose(ctx, entity, transform, new Vector3(entry.PositionX, entry.PositionY, entry.PositionZ),
                    transform.Forward == default ? Vector3.forward : transform.Forward);
                transform.Scale = ResolveScale(entry.Scale, transform.Scale);
            }
        }

        public static void ApplyDespawn(BattleContext ctx, ActorDespawnData[] entries)
        {
            if (ctx == null || entries == null || entries.Length == 0) return;

            var world = ctx.EntityWorld;
            var lookup = ctx.EntityLookup;
            if (world == null || lookup == null) return;

            var snapshots = ctx.FrameSnapshots;
            var generation = ctx.SnapshotRoutingGeneration;
            bool IsCurrent() => ctx.IsCurrentSnapshotRouting(generation, snapshots) &&
                ReferenceEquals(ctx.EntityWorld, world) && ReferenceEquals(ctx.EntityLookup, lookup);

            for (int i = 0; i < entries.Length; i++)
            {
                if (!IsCurrent()) return;
                var entry = entries[i];
                if (entry.ActorId <= 0) continue;
                var netId = new BattleNetId(entry.ActorId);
                lookup.TryResolve(world, netId, out var entity);
                ctx.ForgetActorIdentity(entry.ActorId);

                ctx.ViewVfxManager?.DestroyVfxByFollowTargetActorId(
                    ctx.ViewVfxNode,
                    entry.ActorId);
                if (!IsCurrent()) return;

                if (entity.IsValid)
                {
                    ctx.NotifyActorDespawning(entity, entry.Reason);
                    if (!IsCurrent()) return;
                }

                RemoveActor(world, lookup, entry.ActorId, entity);
            }
        }

        /// <summary>
        /// 按既有表现种类调用工厂。调用方先检查是否拥有创建权限及所需的出生字段。
        /// </summary>
        internal static IEntity CreateActor(BattleEntityFactory factory, BattleNetId netId,
            ActorSpawnKind kind, int code, int ownerActorId)
        {
            switch (kind)
            {
                case ActorSpawnKind.Projectile: return factory.CreateProjectile(netId, new BattleNetId(ownerActorId), code);
                case ActorSpawnKind.Minion: return factory.CreateMinion(netId, code);
                case ActorSpawnKind.Summon: return factory.CreateSummon(netId, code, new BattleNetId(ownerActorId));
                case ActorSpawnKind.Building: return factory.CreateBuilding(netId, code);
                default: return factory.CreateCharacter(netId, code);
            }
        }

        /// <summary>
        /// 写入已解析的姿态并追加标脏；方向换算、缩放覆盖和缺失组件处理仍归各适配入口。
        /// 主视图直接纠正传空上下文，沿用该路径原有的刷新方式。
        /// </summary>
        internal static void ApplyPose(IBattleEntityContext context, IEntity entity, BattleTransformComponent transform,
            Vector3 position, Vector3 forward)
        {
            transform.Position = position;
            transform.Forward = forward;
            if (context != null) GetDirtyEntities(context, 8).Add(entity.Id);
        }

        /// <summary>
        /// 销毁已绑定的表现实体后解绑。已知原因的通知、身份和跟随特效清理须由上层先完成。
        /// </summary>
        internal static void RemoveActor(IECWorld world, BattleEntityLookup lookup, int actorId)
        {
            lookup.TryResolve(world, new BattleNetId(actorId), out var entity);
            RemoveActor(world, lookup, actorId, entity);
        }

        private static void RemoveActor(IECWorld world, BattleEntityLookup lookup, int actorId, IEntity entity)
        {
            /*
             * 只撤销捕获实例的映射，销毁回调中新建的同 ActorId 实例仍保留。
             */
            if (entity.World == null)
            {
                var netId = new BattleNetId(actorId);
                if (!lookup.TryResolve(world, netId, out _)) lookup.Unbind(netId);
                return;
            }
            var id = entity.Id;
            if (entity.IsValid) entity.Destroy();
            lookup.Unbind(new BattleNetId(actorId), id);
        }

        private static void UpdateExistingSpawnEntity(IEntity entity, ActorSpawnData entry)
        {
            if (entity.TryGetRef(out BattleEntityMetaComponent meta) && meta != null)
            {
                meta.Kind = entry.IsProjectile
                    ? BattleEntityKind.Projectile
                    : entry.IsMinion
                        ? BattleEntityKind.Minion
                        : entry.IsSummon
                            ? BattleEntityKind.Summon
                            : entry.IsBuilding
                                ? BattleEntityKind.Building
                        : BattleEntityKind.Character;
                meta.EntityCode = entry.EntityCode;
            }

            if (entry.IsProjectile
                && entity.TryGetRef(out BattleProjectileComponent projectile)
                && projectile != null)
            {
                projectile.OwnerNetId = new BattleNetId(entry.OwnerActorId);
            }
        }

        private static Vector3 ResolveForward(float x, float y, float z, Vector3 fallback)
        {
            var forward = new Vector3(x, y, z);
            if (forward.sqrMagnitude > 0.0001f) return forward.normalized;
            if (fallback.sqrMagnitude > 0.0001f) return fallback.normalized;
            return Vector3.forward;
        }

        private static Vector3 ResolveScale(float scale, Vector3 fallback)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale < 0f)
                return fallback == default ? Vector3.one : fallback;
            return new Vector3(scale, scale, scale);
        }

        private static List<IEntityId> GetDirtyEntities(IBattleEntityContext ctx, int capacity)
        {
            var dirty = ctx.DirtyEntities;
            if (dirty == null)
            {
                dirty = new List<IEntityId>(capacity);
                ctx.DirtyEntities = dirty;
            }
            /* 多个生产方只追加；SharedDirtySync 消费成功项，保留尚未就绪项，不在这里清空。 */

            return dirty;
        }

        private static void LogMissingEntityRuntime(string logContext, string operation)
        {
            if (string.IsNullOrEmpty(logContext)) return;

            Log.Error($"[{logContext}] {operation} ignored: BattleContext entity wiring not ready.");
        }
    }
}

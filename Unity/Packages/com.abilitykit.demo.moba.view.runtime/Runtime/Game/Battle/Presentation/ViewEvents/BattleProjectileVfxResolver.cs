using AbilityKit.Ability.Share.Effect;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.View.Abstractions.Shared.Types;
using AbilityKit.Game.Flow;
using UnityEngine;
using AbstractBattleProjectileTriggerHitInput = AbilityKit.Demo.Moba.View.Abstractions.Battle.View.BattleProjectileTriggerHitInput;
using AbstractBattleProjectileVfxIds = AbilityKit.Demo.Moba.View.Abstractions.Battle.View.BattleProjectileVfxIds;
using AbstractBattleProjectileVfxResolver = AbilityKit.Demo.Moba.View.Abstractions.Battle.View.BattleProjectileVfxResolver;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    internal sealed class BattleProjectileVfxResolver
    {
        private readonly BattleViewResourceProvider _resources;
        private readonly BattleProjectileTriggerHitInputResolver _triggerInputs;
        private readonly BattleProjectileSnapshotVfxIdResolver _snapshotVfxIds;
        private readonly AbstractBattleProjectileVfxResolver _resolver;

        public BattleProjectileVfxResolver(
            BattleViewResourceProvider resources = null,
            BattleProjectileTriggerHitInputResolver triggerInputs = null,
            BattleProjectileSnapshotVfxIdResolver snapshotVfxIds = null,
            AbstractBattleProjectileVfxResolver resolver = null)
        {
            _resources = BattleViewResourceProvider.OrDefault(resources);
            _triggerInputs = triggerInputs ?? new BattleProjectileTriggerHitInputResolver();
            _resolver = resolver ?? new AbstractBattleProjectileVfxResolver();
            _snapshotVfxIds = snapshotVfxIds ?? new BattleProjectileSnapshotVfxIdResolver(_resolver);
        }

        public bool TryResolveTriggerHit(in ProjectileHitEvent evt, out int vfxId, out Vector3 position, out int projectileId)
        {
            vfxId = 0;
            position = default;
            projectileId = 0;

            if (!_triggerInputs.TryResolve(in evt, out var input)) return false;

            var projectile = _resources.TryGetProjectile(input.TemplateId);
            if (projectile == null)
            {
                BattleViewFallbackPolicy.AllowFallback("projectile.config:" + input.TemplateId);
                return false;
            }

            if (projectile.UsesHitOrdinalCue) return false;

            projectileId = input.ProjectileId;

            var abstractInput = new AbstractBattleProjectileTriggerHitInput(input.TemplateId, ToMobaFloat3(input.HitPoint));
            var vfxIds = ToVfxIds(projectile);
            if (!_resolver.TryResolveTriggerHit(in abstractInput, in vfxIds, out var abstractSpec)) return false;

            vfxId = abstractSpec.VfxId > 0
                ? abstractSpec.VfxId
                : BattleViewFallbackPolicy.DevelopmentOnly(
                    BattleViewPlaceholderIds.ProjectileHitVfx,
                    "projectile.hit-vfx:" + input.TemplateId);
            if (vfxId <= 0) return false;
            position = ToUnityVector3(abstractSpec.Position);
            return true;
        }

        public int ResolveSnapshotVfxId(int templateId, ProjectilePresentationEventKind kind)
        {
            if (templateId <= 0) return 0;

            var projectile = _resources.TryGetProjectile(templateId);
            var vfxId = _snapshotVfxIds.Resolve(projectile, kind);
            if (vfxId > 0) return vfxId;

            return kind == ProjectilePresentationEventKind.Spawn
                ? BattleViewFallbackPolicy.DevelopmentOnly(
                    BattleViewPlaceholderIds.ProjectileSpawnVfx,
                    "projectile.spawn-vfx:" + templateId)
                : 0;
        }

        internal bool UsesFlightArcCue(int templateId) => _resources.TryGetProjectile(templateId)?.UsesFlightArcCue == true;

        internal bool IsBouncing(int templateId) =>
            _resources.TryGetProjectile(templateId)?.HitPolicyKind == ProjectileHitPolicyKind.Bounce;

        public Vector3 ResolveSnapshotPosition(float x, float y, float z)
        {
            return ToUnityVector3(_resolver.ResolveSnapshotPosition(x, y, z));
        }

        private static AbstractBattleProjectileVfxIds ToVfxIds(ProjectileMO projectile)
        {
            if (projectile == null) return default;
            return new AbstractBattleProjectileVfxIds(
                projectile.VfxId,
                projectile.OnSpawnVfxId,
                projectile.OnHitVfxId,
                projectile.OnExpireVfxId);
        }

        private static MobaFloat3 ToMobaFloat3(Vector3 value)
        {
            return new MobaFloat3(value.x, value.y, value.z);
        }

        private static Vector3 ToUnityVector3(MobaFloat3 value)
        {
            return new Vector3(value.X, value.Y, value.Z);
        }
    }

    internal readonly struct BattleProjectileTriggerHitInput
    {
        public BattleProjectileTriggerHitInput(int templateId, in Vector3 hitPoint, int projectileId = 0)
        {
            TemplateId = templateId;
            HitPoint = hitPoint;
            ProjectileId = projectileId;
        }

        public int TemplateId { get; }
        public Vector3 HitPoint { get; }
        /// <summary>
        /// Used for cross-source deduplication between Trigger and Snapshot paths.
        /// </summary>
        public int ProjectileId { get; }
    }

    internal sealed class BattleProjectileTriggerHitInputResolver
    {
        public bool TryResolve(in ProjectileHitEvent evt, out BattleProjectileTriggerHitInput input)
        {
            if (evt.TemplateId <= 0)
            {
                input = default;
                return false;
            }

            var position = new Vector3(evt.Point.X, evt.Point.Y, evt.Point.Z);
            input = new BattleProjectileTriggerHitInput(evt.TemplateId, in position, evt.Projectile.Value);
            return true;
        }
    }

    internal sealed class BattleProjectileSnapshotVfxIdResolver
    {
        private readonly AbstractBattleProjectileVfxResolver _resolver;

        public BattleProjectileSnapshotVfxIdResolver(AbstractBattleProjectileVfxResolver resolver = null)
        {
            _resolver = resolver ?? new AbstractBattleProjectileVfxResolver();
        }

        public int Resolve(ProjectileMO projectile, ProjectilePresentationEventKind kind)
        {
            if (projectile == null) return 0;
            if (kind == ProjectilePresentationEventKind.Hit && projectile.UsesHitOrdinalCue) return 0;

            var vfxIds = new AbstractBattleProjectileVfxIds(
                projectile.VfxId,
                projectile.OnSpawnVfxId,
                projectile.OnHitVfxId,
                projectile.OnExpireVfxId);
            return _resolver.ResolveSnapshotVfxId(in vfxIds, (int)kind);
        }
    }
}

using AbilityKit.Ability.Share.Effect;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Flow;
using UnityEngine;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    internal sealed class BattleProjectileVfxResolver
    {
        private readonly BattleViewResourceProvider _resources;
        private readonly BattleProjectileTriggerHitInputResolver _triggerInputs;
        public BattleProjectileVfxResolver(
            BattleViewResourceProvider resources = null,
            BattleProjectileTriggerHitInputResolver triggerInputs = null)
        {
            _resources = BattleViewResourceProvider.OrDefault(resources);
            _triggerInputs = triggerInputs ?? new BattleProjectileTriggerHitInputResolver();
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

            if (projectile.OnHitVfxId <= 0) return false;

            vfxId = projectile.OnHitVfxId;
            position = input.HitPoint;
            return true;
        }

        public int ResolveSnapshotVfxId(int templateId, ProjectilePresentationEventKind kind)
        {
            if (templateId <= 0) return 0;

            var projectile = _resources.TryGetProjectile(templateId);
            var vfxId = ResolveConfiguredSnapshotVfxId(projectile, kind);
            if (vfxId > 0) return vfxId;

            return kind == ProjectilePresentationEventKind.Spawn
                ? BattleViewFallbackPolicy.DevelopmentOnly(
                    BattleViewPlaceholderIds.ProjectileSpawnVfx,
                    "projectile.spawn-vfx:" + templateId)
                : 0;
        }

        /// <summary>
        /// 为运行时及预览映射已加载的投射物配置，不应用宿主的资源回退。
        /// </summary>
        internal static int ResolveConfiguredSnapshotVfxId(ProjectileMO projectile, ProjectilePresentationEventKind kind)
        {
            return projectile == null ? 0 : BattleProjectileVfxPolicy.ResolveSnapshotVfxId(
                kind, projectile.VfxId, projectile.OnSpawnVfxId, projectile.OnHitVfxId,
                projectile.OnExpireVfxId, projectile.UsesHitOrdinalCue);
        }

        internal bool UsesFlightArcCue(int templateId) => _resources.TryGetProjectile(templateId)?.UsesFlightArcCue == true;

        internal bool IsBouncing(int templateId) =>
            _resources.TryGetProjectile(templateId)?.HitPolicyKind == ProjectileHitPolicyKind.Bounce;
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
}

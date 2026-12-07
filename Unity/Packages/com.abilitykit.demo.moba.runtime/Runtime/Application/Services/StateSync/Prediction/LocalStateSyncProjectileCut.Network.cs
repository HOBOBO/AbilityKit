using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class LocalStateSyncProjectileCut
    {
        internal int NetworkMask => _mask;
        internal void WriteNetwork(ref MobaSkillRecoveryPayload payload)
        {
            if (!IsRosterFlight || Hit != null) throw new InvalidOperationException("N1 需要无命中的固定角色名单。");
            var values = ProjectileService.ExportStraightFlightValues(_flight, new FrameIndex(_stamp.Tick), _mask, _ownerCollider);
            payload.NextProjectileId = values.NextId;
            payload.NextFilterKey = values.NextFilterKey;
            payload.OwnerColliderId = _ownerCollider;
            payload.Projectiles = Array.Empty<MobaSkillRecoveryProjectile>();
            if (values.Flight is { } flight)
            {
                var entry = _links.Projectiles[0];
                payload.Projectiles = new[] { new MobaSkillRecoveryProjectile
                {
                    Physics = LocalStateSyncSkillValues.Physics(in flight),
                    Link = new MobaSkillRecoveryLink
                    {
                        ProjectileId = entry.ProjectileId, ActorId = entry.ActorId, EntityVersion = _version, Team = _team,
                        ModelId = _modelId ?? -1, OwnerCollider = _ownerCollider, ProjectileCollider = _projectileCollider,
                        Pose = LocalStateSyncSkillValues.Pose(in _pose), SourceContextId = entry.Source.SourceContextId,
                        SourceRootContextId = entry.Source.RootContextId, SourceOwnerContextId = entry.Source.OwnerContextId,
                        Origin = LocalStateSyncSkillValues.Origin(entry.Source.Origin)
                    }
                } };
            }
            payload.RetiredLinks = _links.Retired.Select(entry => new MobaSkillRecoveryRetiredLink
                { ProjectileId = entry.ProjectileId, ActorId = entry.ActorId }).ToArray();
        }

        private LocalStateSyncProjectileCut(in LocalStateSyncCastStamp stamp, in MobaSkillRecoveryPayload payload,
            MobaSkillCastRuntimeServiceSnapshot casts, IReadOnlyList<MobaExecutionContextNode> contexts)
        {
            _stamp = stamp; _mask = payload.Mask; _nextActorId = payload.NextActorId; _roleCount = payload.Roles.Length;
            _casts = casts; _contexts = contexts; _nextContext = payload.NextContextId;
            _economy = new MobaSkillEconomyServiceSnapshot(null, null, null); IsRosterFlight = true;
            var active = payload.Projectiles.Length == 1 ? payload.Projectiles[0] : (MobaSkillRecoveryProjectile?)null;
            var physical = active.HasValue ? LocalStateSyncSkillValues.Physics(active.Value.Physics) : (ProjectileStraightFlightItem?)null;
            _ownerCollider = payload.OwnerColliderId;
            var values = new ProjectileStraightFlightValues(stamp.Tick, payload.NextProjectileId, payload.NextFilterKey, physical);
            _flight = ProjectileService.ReadStraightFlightValues(in values, new FrameIndex(stamp.Tick), _mask, _ownerCollider);
            var links = Array.Empty<MobaProjectileLinkRollbackEntry>();
            if (active is { } row)
            {
                _version = row.Link.EntityVersion; _team = row.Link.Team; _modelId = row.Link.ModelId < 0 ? null : row.Link.ModelId;
                _pose = LocalStateSyncSkillValues.Pose(in row.Link.Pose); _projectileCollider = row.Link.ProjectileCollider;
                var cast = casts.Runtimes.Single(); var retain = casts.Retains.Single();
                var handle = new MobaSkillCastRuntimeHandle(cast.RuntimeId, cast.Generation, cast.RootContextId);
                var origin = LocalStateSyncSkillValues.Origin(in row.Link.Origin);
                var source = new ProjectileSourceContext(stamp.Scope.ActorId, cast.TargetActorId, _flight.TemplateId,
                    row.Link.SourceContextId, row.Link.SourceRootContextId, row.Link.SourceOwnerContextId, in handle, in origin);
                links = new[] { new MobaProjectileLinkRollbackEntry(row.Link.ProjectileId, row.Link.ActorId, in source, in retain) };
            }
            _links = new MobaProjectileLinkRollbackState(links, payload.RetiredLinks.Select(entry =>
                new MobaProjectileRetiredLinkRollbackEntry(entry.ProjectileId, entry.ActorId)).ToArray(),
                Array.Empty<MobaProjectileLauncherLinkRollbackEntry>());
        }

        internal static LocalStateSyncProjectileCut ReadNetwork(in LocalStateSyncCastStamp stamp, in MobaSkillRecoveryPayload payload,
            MobaSkillCastRuntimeServiceSnapshot casts, IReadOnlyList<MobaExecutionContextNode> contexts) => new(in stamp, in payload, casts, contexts);
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;
using AbilityKit.Deterministic;
using AbilityKit.Combat.Collision;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 实现投射物世界的定点运动段扫掠、命中响应和弹射续接。
    /// </summary>
    public sealed partial class ProjectileWorld
    {
        /// <summary>
        /// 保存一次帧扫掠的运动输入及处理后的落点，供帧推进逻辑回写。
        /// </summary>
        private struct ProjectileSweepState
        {
            public readonly bool ArcSweepPending;
            public readonly FixedVec3 ArcSweepStart;
            public readonly FixedVec3 ArcSweepEnd;
            public readonly Fixed64 ArcProgressStart;
            public readonly Fixed64 ArcProgressEnd;
            public readonly Fixed64 Move;
            public readonly FixedVec3 Direction;
            public FixedVec3 Position;

            public ProjectileSweepState(bool arcSweepPending, in FixedVec3 arcSweepStart, in FixedVec3 arcSweepEnd,
                Fixed64 arcProgressStart, Fixed64 arcProgressEnd, in FixedVec3 direction, Fixed64 move, in FixedVec3 position)
            {
                ArcSweepPending = arcSweepPending;
                ArcSweepStart = arcSweepStart;
                ArcSweepEnd = arcSweepEnd;
                ArcProgressStart = arcProgressStart;
                ArcProgressEnd = arcProgressEnd;
                Direction = direction;
                Move = move;
                Position = position;
            }
        }

        /*
         * 扫掠当前运动段，在碰撞循环中应用过滤、身份去重和命中策略，并返回是否退出。
         */
        private bool SweepProjectile(Projectile p, int frame, Fixed64 fixedDeltaSeconds,
            List<ProjectileHitEvent> hitEvents, List<ProjectileExitEvent> exitEvents, ref ProjectileSweepState state)
        {
            var arcSweepPending = state.ArcSweepPending;
            var arcSweepStart = state.ArcSweepStart;
            var arcSweepEnd = state.ArcSweepEnd;
            var arcProgressStart = state.ArcProgressStart;
            var arcProgressEnd = state.ArcProgressEnd;
            var dir = state.Direction;
            var move = state.Move;
            var remaining = move;

            /*
             * 限制单帧内穿透、跳过候选等继续推进分支的处理次数，避免反复处理同一小段。
             */
            const int maxHitsPerStep = 8;
            var hitCount = 0;
            var origin = p.Position;

            /*
             * 同帧内排除已处理的碰撞体；下帧重新建立排除列表。是否跨帧去重，另由角色命中历史及冷却规则决定。
             */
            var hitColliderIdsThisTick = p.HitColliderIdsThisTick;
            Array.Clear(hitColliderIdsThisTick, 0, hitColliderIdsThisTick.Length);
            var hitColliderCount = 0;
            var skippedDistanceThisTick = Fixed64.Zero;
            if (p.IgnoreCollider.Value != 0)
            {
                hitColliderIdsThisTick[hitColliderCount++] = p.IgnoreCollider.Value;
            }

            while (remaining > Fixed64.Zero)
            {
                RaycastHit hit;
                Fixed64 sweptDistance;
                if (arcSweepPending)
                {
                    arcSweepPending = false;
                    if (_collisionQueries.TrySweepTrackingArcSegments(
                            arcSweepStart,
                            arcSweepEnd,
                            arcProgressStart,
                            arcProgressEnd,
                            p.TrackingArcHeight,
                            p.TrackingArcStartY,
                            p.TrackingArcEndY,
                            p.CollisionLayerMask,
                            hitColliderIdsThisTick,
                            hitColliderCount,
                            p.CollisionHalfExtents,
                            out hit,
                            out sweptDistance,
                            out var segmentDirection))
                    {
                        dir = segmentDirection;
                    }
                    else
                    {
                        origin = arcSweepEnd;
                        remaining = Fixed64.Zero;
                        break;
                    }
                }
                else if (!_collisionQueries.TrySweepSkippingIgnored(origin, dir, remaining, p.CollisionLayerMask, hitColliderIdsThisTick, hitColliderCount, p.CollisionHalfExtents, out hit))
                {
                    /*
                     * 剩余直线段没有可报告的碰撞，直接使用该段末端作为落点。
                     */
                    origin = origin + dir * remaining;
                    remaining = Fixed64.Zero;
                    break;
                }
                else
                {
                    sweptDistance = Fixed64.FromSingle(hit.Distance);
                }

                var cumulativeHitDistance = p.DistanceTravelled + skippedDistanceThisTick + sweptDistance;
                var elapsedAtHit = p.ElapsedSeconds + ProjectileCollisionQueries.EstimateElapsedWithinTick(
                    fixedDeltaSeconds, skippedDistanceThisTick + sweptDistance, move);
                var hitEvt = new ProjectileHitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, hit.Collider, hit.Distance, hit.Point, hit.Normal, frame, hitCount: 0,
                    spawnPosition: p.SpawnPosition.ToVec3(), distanceTravelled: cumulativeHitDistance.ToSingle(), elapsedFrames: Math.Max(0, frame - p.SpawnFrame), spawnFrame: p.SpawnFrame, elapsedSeconds: elapsedAtHit.ToSingle());
                var collisionResponse = ResolveCollisionResponse(p, hit.Collider, frame);

                if (collisionResponse == ProjectileCollisionResponse.Block)
                {
                    exitEvents?.Add(new ProjectileExitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId,
                        ProjectileExitReason.Blocked, frame, hit.Point, hit.Collider));
                    return true;
                }

                /*
                 * 忽略响应和冷却中的最近命中体都不计为命中；越过接触点后继续查找候选。
                 */
                if (collisionResponse == ProjectileCollisionResponse.Ignore)
                {
                    skippedDistanceThisTick += sweptDistance + EpsilonAdvance;
                    if (hitColliderCount < hitColliderIdsThisTick.Length)
                    {
                        hitColliderIdsThisTick[hitColliderCount++] = hit.Collider.Value;
                    }

                    origin = hit.Point.ToFixed() + dir * EpsilonAdvance;
                    remaining -= sweptDistance + EpsilonAdvance;
                    hitCount++;
                    if (hitCount >= maxHitsPerStep || remaining <= Fixed64.Zero)
                    {
                        remaining = Fixed64.Zero;
                        break;
                    }
                    continue;
                }

                if (p.HitCooldownFrames > 0 && hit.Collider.Equals(p.LastHitCollider) && frame < p.LastHitAllowedFrame)
                {
                    skippedDistanceThisTick += sweptDistance + EpsilonAdvance;
                    if (hitColliderCount < hitColliderIdsThisTick.Length)
                    {
                        hitColliderIdsThisTick[hitColliderCount++] = hit.Collider.Value;
                    }

                    origin = hit.Point.ToFixed() + dir * EpsilonAdvance;
                    remaining -= sweptDistance + EpsilonAdvance;
                    hitCount++;
                    if (hitCount >= maxHitsPerStep || remaining <= Fixed64.Zero)
                    {
                        remaining = Fixed64.Zero;
                        break;
                    }
                    continue;
                }

                /*
                 * 弹射和按角色去重都需在执行命中策略之前检查已接受的角色。
                 * 同一角色的多个碰撞体会共享该记录；按程去重时返程改用独立记录。
                 */
                var candidateActorId = 0;
                var identityProvider = p.HitIdentityPolicy != ProjectileHitIdentityPolicy.Collider
                    ? _actorIdentityProvider : p.HitPolicyKind == ProjectileHitPolicyKind.Bounce ? _bounceTargetProvider : null;
                var hasActorIdentity = identityProvider != null &&
                    identityProvider.TryResolveActorId(hit.Collider, out candidateActorId) && candidateActorId > 0;
                var acceptedActors = p.HitIdentityPolicy == ProjectileHitIdentityPolicy.OncePerActorPerLeg && p.IsReturning
                    ? p.ReturnHitActorIds : p.HitActorIds;
                if (hasActorIdentity && acceptedActors.Contains(candidateActorId))
                {
                    skippedDistanceThisTick += sweptDistance + EpsilonAdvance;
                    if (hitColliderCount < hitColliderIdsThisTick.Length)
                    {
                        hitColliderIdsThisTick[hitColliderCount++] = hit.Collider.Value;
                    }

                    origin = hit.Point.ToFixed() + dir * EpsilonAdvance;
                    remaining -= sweptDistance + EpsilonAdvance;
                    hitCount++;
                    if (hitCount >= maxHitsPerStep || remaining <= Fixed64.Zero)
                    {
                        remaining = Fixed64.Zero;
                        break;
                    }
                    continue;
                }

                var alreadyHitThisTick = false;
                for (int hc = 0; hc < hitColliderCount; hc++)
                {
                    if (hitColliderIdsThisTick[hc] == hit.Collider.Value)
                    {
                        alreadyHitThisTick = true;
                        break;
                    }
                }

                if (alreadyHitThisTick)
                {
                    skippedDistanceThisTick += sweptDistance + EpsilonAdvance;
                    origin = hit.Point.ToFixed() + dir * EpsilonAdvance;
                    remaining -= sweptDistance + EpsilonAdvance;
                    hitCount++;
                    if (hitCount >= maxHitsPerStep || remaining <= Fixed64.Zero)
                    {
                        remaining = Fixed64.Zero;
                        break;
                    }
                    continue;
                }

                if (hitColliderCount < hitColliderIdsThisTick.Length)
                {
                    hitColliderIdsThisTick[hitColliderCount++] = hit.Collider.Value;
                }

                if (hasActorIdentity) acceptedActors.Add(candidateActorId);
                p.TotalHitCount++;
                var hitDistance = p.DistanceTravelled + skippedDistanceThisTick + sweptDistance;
                var elapsedAtAcceptedHit = p.ElapsedSeconds + ProjectileCollisionQueries.EstimateElapsedWithinTick(
                    fixedDeltaSeconds, skippedDistanceThisTick + sweptDistance, move);
                hitEvents?.Add(new ProjectileHitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, hit.Collider, hit.Distance, hit.Point, hit.Normal, frame, p.TotalHitCount,
                    p.SpawnPosition.ToVec3(), hitDistance.ToSingle(), Math.Max(0, frame - p.SpawnFrame), p.SpawnFrame, elapsedAtAcceptedHit.ToSingle()));
                if (p.HitCooldownFrames > 0)
                {
                    p.LastHitCollider = hit.Collider;
                    p.LastHitAllowedFrame = frame + p.HitCooldownFrames;
                }

                var hitsRemaining = p.HitsRemaining;
                var shouldExit = collisionResponse == ProjectileCollisionResponse.HitAndStop ||
                    collisionResponse != ProjectileCollisionResponse.HitAndContinue &&
                    (p.HitPolicy ?? ExitOnHitPolicy.Instance).ShouldExitOnHit(in hitEvt, ref hitsRemaining);
                p.HitsRemaining = hitsRemaining;

                if (shouldExit)
                {
                    exitEvents?.Add(new ProjectileExitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, ProjectileExitReason.Hit, frame, hit.Point));
                    return true;
                }

                /*
                 * 若弹射更换目标，先重建追踪段；带弧线时在本次接触点停步，从下一帧推进新弧线。
                 */
                if (p.HitPolicyKind == ProjectileHitPolicyKind.Bounce)
                {
                    if (_bounceTargetProvider == null ||
                        !_bounceTargetProvider.TryResolveActorId(hit.Collider, out var hitActorId) || hitActorId <= 0)
                    {
                        exitEvents?.Add(new ProjectileExitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, ProjectileExitReason.Hit, frame, hit.Point));
                        return true;
                    }

                    if (!p.HitActorIds.Contains(hitActorId)) p.HitActorIds.Add(hitActorId);
                    if (!_bounceTargetProvider.TrySelectNextTarget(p.OwnerId, hitActorId, hit.Point, p.HitActorIds,
                            p.BounceSearchRadius.ToSingle(),
                            out var nextActorId, out var nextTargetPosition) ||
                        nextActorId <= 0 || p.HitActorIds.Contains(nextActorId))
                    {
                        exitEvents?.Add(new ProjectileExitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, ProjectileExitReason.Hit, frame, hit.Point));
                        return true;
                    }

                    var nextDirection = nextTargetPosition.ToFixed() - hit.Point.ToFixed();
                    if (nextDirection.SqrMagnitude <= Fixed64.Zero)
                    {
                        exitEvents?.Add(new ProjectileExitEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, ProjectileExitReason.Hit, frame, hit.Point));
                        return true;
                    }

                    var fixedArcDuration = p.TrackingArcDuration;
                    var arcDurationConfigured = p.TrackingArcDurationConfigured;
                    var nextPlanar = new FixedVec3(
                        nextTargetPosition.X.ToFixed() - hit.Point.ToFixed().X,
                        Fixed64.Zero,
                        nextTargetPosition.Z.ToFixed() - hit.Point.ToFixed().Z);
                    p.TrackingTargetActorId = nextActorId;
                    p.TrackingArcDurationConfigured = arcDurationConfigured;
                    if (arcDurationConfigured)
                    {
                        p.TrackingArcDuration = fixedArcDuration;
                    }
                    else if (p.Speed > Fixed64.Zero)
                    {
                        p.TrackingArcDuration = nextPlanar.Magnitude / p.Speed;
                    }
                    else
                    {
                        p.TrackingArcDuration = Fixed64.Zero;
                    }
                    p.TrackingArcElapsed = Fixed64.Zero;
                    p.TrackingArcStartY = hit.Point.ToFixed().Y;
                    p.TrackingArcEndY = nextTargetPosition.Y.ToFixed();
                    p.TrackingArcHeight = p.TrackingArcBaseHeight + nextPlanar.Magnitude * p.TrackingArcHeightPerUnit;
                    p.Direction = nextDirection.Normalized;
                    dir = p.Direction;
                    arcSweepPending = false;
                    if (p.TrackingArcHeight > Fixed64.Zero)
                    {
                        origin = hit.Point.ToFixed();
                        remaining = Fixed64.Zero;
                        break;
                    }
                }

                origin = hit.Point.ToFixed() + dir * EpsilonAdvance;
                remaining -= sweptDistance + EpsilonAdvance;
                hitCount++;
                if (hitCount >= maxHitsPerStep || remaining <= Fixed64.Zero)
                {
                    /*
                     * 达到单帧推进上限或耗尽剩余距离后，不再处理本帧候选。
                     */
                    remaining = Fixed64.Zero;
                    break;
                }
            }

            state.Position = origin;
            return false;
        }
    }
}

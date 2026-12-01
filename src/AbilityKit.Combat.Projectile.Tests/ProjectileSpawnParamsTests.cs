using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using Xunit;

namespace AbilityKit.Combat.Projectile.Tests;

public sealed class ProjectileSpawnParamsTests
{
    [Fact]
    public void Each_copy_preserves_all_unrelated_spawn_fields()
    {
        var policy = new TestPolicy();
        var filter = new TestFilter();
        var original = Spawn();
        var direction = new Vec3(3, -1, -2);
        var position = new Vec3(4, 5, 6);

        Assert.Equal(Spawn(direction: direction), original.WithDirection(direction));
        Assert.Equal(Spawn(position: position), original.WithPosition(position));
        Assert.Equal(Spawn(speed: 10), original.WithSpeed(10));
        Assert.Equal(Spawn(lifetime: 40), original.WithLifetimeFrames(40));
        Assert.Equal(Spawn(frame: 80), original.WithSpawnFrame(80));
        Assert.Equal(Spawn(slotIndex: 1, slotCount: 2), original.WithPatternSlot(1, 2));
        Assert.Equal(Spawn(arcHeight: 4, arcDuration: 2), original.WithTrackingArc(4, 2));
        Assert.Equal(Spawn(arcHeightPerUnit: .5f), original.WithTrackingArcHeightPerUnit(.5f));
        Assert.Equal(Spawn(hitParam: 5, usePolicy: false), original.WithHitPolicyParam(5));
        Assert.Null(original.WithHitPolicyParam(original.HitPolicyParam).HitPolicy);
        Assert.Same(policy, original.WithSpawnFrame(80).HitPolicy);
        Assert.Same(filter, original.WithHitPolicyParam(5).HitFilter);
        Assert.Equal(Spawn(), original);

        ProjectileSpawnParams Spawn(Vec3? position = null, Vec3? direction = null, float speed = 5,
            int lifetime = 30, int frame = 11, int slotIndex = 2, int slotCount = 4,
            float arcHeight = 2, float arcDuration = 1, float arcHeightPerUnit = .25f,
            int hitParam = 3, bool usePolicy = true) => new(
            1, 2, 3, 4, frame, position ?? new Vec3(1, 2, 3), direction ?? new Vec3(2, 3, 4),
            speed, 20, 7, .125f, lifetime, 60, 1 << 2, new ColliderId(8),
            hitPolicy: usePolicy ? policy : null, hitsRemaining: 2, hitPolicyKind: ProjectileHitPolicyKind.Pierce,
            hitPolicyParam: hitParam, tickIntervalFrames: 4, hitFilter: filter, hitCooldownFrames: 6,
            startSuspended: true, patternSlotIndex: slotIndex, patternSlotCount: slotCount,
            trackingTargetActorId: 9, collisionHalfExtents: new Vec3(.1f, .2f, .3f), trackingArcHeight: arcHeight,
            trackingArcDurationSeconds: arcDuration, bounceSearchRadius: 12, trackingArcHeightPerUnit: arcHeightPerUnit,
            hitFilterKey: 10, hitIdentityPolicy: ProjectileHitIdentityPolicy.OncePerActorPerLeg,
            maxDistanceResponse: ProjectileMaxDistanceResponse.SuspendAtDestination);
    }

    [Fact]
    public void Copies_keep_constructor_clamping_and_optional_duration_reset()
    {
        var spawn = default(ProjectileSpawnParams).WithSpawnFrame(20);
        Assert.Equal(1, spawn.PatternSlotCount);
        var slot = spawn.WithPatternSlot(-2, 0);
        Assert.Equal(0, slot.PatternSlotIndex);
        Assert.Equal(1, slot.PatternSlotCount);
        var arc = spawn.WithTrackingArc(2, 1).WithTrackingArc(-3).WithTrackingArcHeightPerUnit(-1);
        Assert.Equal(0f, arc.TrackingArcHeight);
        Assert.Equal(0f, arc.TrackingArcDurationSeconds);
        Assert.Equal(0f, arc.TrackingArcHeightPerUnit);
    }

    private sealed class TestPolicy : IProjectileHitPolicy
    {
        public bool ShouldExitOnHit(in ProjectileHitEvent hit, ref int hitsRemaining) => false;
    }

    private sealed class TestFilter : IProjectileHitFilter
    {
        public bool ShouldHit(int ownerId, ColliderId collider, int frame) => true;
    }
}

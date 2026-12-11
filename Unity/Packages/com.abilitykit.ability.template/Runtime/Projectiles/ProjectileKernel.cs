using System;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    internal struct ProjectileComponent : IEntityComponent
    {
        public uint Id, SourceId;
        public int SourceTeam, SkillId, Damage, RemainingTicks, OnHitAreaId;
        public double X, Y, DirectionX, DirectionY, TravelPerTick;
    }

    internal sealed class ProjectileDescriptor : GenericEntityDescriptor<ProjectileComponent> { }

    internal static class ProjectileKernel
    {
        internal static bool TryContact(in ProjectileComponent projectile, in ActorComponent actor, out double distance)
        {
            var offsetX = actor.X - projectile.X;
            var offsetY = actor.Y - projectile.Y;
            var radiusSquared = (double)actor.Radius * actor.Radius;
            distance = 0;
            if (offsetX * offsetX + offsetY * offsetY <= radiusSquared) return true;

            var projection = offsetX * projectile.DirectionX + offsetY * projectile.DirectionY;
            if (projection <= 0) return false;
            var across = offsetX * projectile.DirectionY - offsetY * projectile.DirectionX;
            var remaining = radiusSquared - across * across;
            if (remaining < 0) return false;
            distance = Math.Max(0, projection - Math.Sqrt(remaining));
            return distance <= projectile.TravelPerTick;
        }
    }
}

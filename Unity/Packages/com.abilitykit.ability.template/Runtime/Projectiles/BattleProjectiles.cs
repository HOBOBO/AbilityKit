#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.World.Svelto;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 持有弹体的标识、在途实体和接触结果；探测与提交分阶段执行。
    /// </summary>
    internal sealed class BattleProjectiles
    {
        private static readonly ExclusiveGroup Projectiles = new ExclusiveGroup();
        private static ExclusiveGroup Actors => ActorDescriptor.Group;
        private readonly SveltoWorldContext _world;
        private readonly int _ticksPerSecond;
        private readonly ActorSpatialIndex? _actorIndex;
        private readonly IBattleTargetFilter? _targetFilter;
        private readonly BattleEffects? _effects;
        private readonly List<Impact> _impacts = new List<Impact>();
        private uint _projectileId;
        private int _projectileCount;

        internal BattleProjectiles(SveltoWorldContext world, int ticksPerSecond, ActorSpatialIndex? actorIndex,
            IBattleTargetFilter? targetFilter, BattleEffects? effects) =>
            (_world, _ticksPerSecond, _actorIndex, _targetFilter, _effects) =
                (world, ticksPerSecond, actorIndex, targetFilter, effects);

        internal int Count => _projectileCount;

        internal void Launch(in ActorComponent source, in ProjectileSkill skill, double directionX, double directionY)
        {
            var nextCount = checked(_projectileCount + 1);
            var id = checked(++_projectileId);
            var initializer = _world.EntityFactory.BuildEntity<ProjectileDescriptor>(id, Projectiles);
            initializer.Init(new ProjectileComponent
            {
                Id = id, SourceId = source.Id, SourceTeam = source.Team, SkillId = skill.Id, Damage = skill.Damage,
                X = source.X, Y = source.Y, DirectionX = directionX, DirectionY = directionY,
                TravelPerTick = (double)skill.Speed / _ticksPerSecond, RemainingTicks = skill.LifetimeTicks,
                OnHitAreaId = skill.OnHitAreaId
            });
            _projectileCount = nextCount;
        }

        internal void Step(long tick, BattleDamage damage)
        {
            _impacts.Clear();
            if (_projectileCount == 0) return;

            CollectImpacts();
            CommitImpacts(tick, damage);
            _world.SubmitEntities();
        }

        private void CollectImpacts()
        {
            var (projectiles, projectileCount) = _world.EntitiesDB.QueryEntities<ProjectileComponent>((ExclusiveGroupStruct)Projectiles);
            var (actors, actorCount) = _world.EntitiesDB.QueryEntities<ActorComponent>((ExclusiveGroupStruct)Actors);
            for (var projectileIndex = 0; projectileIndex < projectileCount; projectileIndex++)
            {
                ref var projectile = ref projectiles[projectileIndex];
                uint targetId = 0;
                var nearest = double.PositiveInfinity;
                var candidates = _actorIndex?.QuerySegment(in actors, actorCount, in projectile) ?? new ActorCandidates(actorCount);
                for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
                {
                    ref var actor = ref actors[candidates[candidateIndex]];
                    if (actor.Health == 0 || actor.Id == projectile.SourceId) continue;
                    if (_targetFilter == null && actor.Team == projectile.SourceTeam) continue;
                    if (!ProjectileKernel.TryContact(in projectile, in actor, out var distance)) continue;
                    if (_targetFilter != null && !_targetFilter.CanHit(projectile.SourceId, projectile.SourceTeam, projectile.SkillId, actor.Read())) continue;
                    if (distance > nearest || (distance == nearest && actor.Id >= targetId)) continue;
                    targetId = actor.Id;
                    nearest = distance;
                }

                if (targetId != 0 || --projectile.RemainingTicks == 0)
                    _impacts.Add(new Impact(in projectile, targetId, targetId == 0 ? 0 : nearest));
                else
                {
                    projectile.X += projectile.DirectionX * projectile.TravelPerTick;
                    projectile.Y += projectile.DirectionY * projectile.TravelPerTick;
                }
            }
        }

        private void CommitImpacts(long tick, BattleDamage damage)
        {
            _impacts.Sort();
            foreach (var impact in _impacts)
            {
                if (impact.TargetId != 0)
                {
                    ref var actor = ref _world.EntitiesDB.QueryEntity<ActorComponent>(impact.TargetId, Actors);
                    if (damage.TryCommit(ref actor, impact.SourceId, impact.SkillId, impact.Damage) && impact.OnHitAreaId != 0)
                    {
                        _effects!.Spawn(impact.OnHitAreaId, impact.SourceId, impact.SourceTeam,
                            impact.SkillId, impact.ContactX, impact.ContactY, tick);
                    }
                }

                _world.EntityFunctions.RemoveEntity<ProjectileDescriptor>(impact.ProjectileId, Projectiles);
                _projectileCount--;
            }
        }

        private readonly struct Impact : IComparable<Impact>
        {
            internal readonly uint ProjectileId, SourceId, TargetId;
            internal readonly int SkillId, Damage, SourceTeam, OnHitAreaId;
            internal readonly double ContactX, ContactY;

            internal Impact(in ProjectileComponent projectile, uint targetId, double distance)
            {
                (ProjectileId, SourceId, TargetId, SkillId, Damage) =
                (projectile.Id, projectile.SourceId, targetId, projectile.SkillId, projectile.Damage);
                (SourceTeam, OnHitAreaId) = (projectile.SourceTeam, projectile.OnHitAreaId);
                ContactX = projectile.X + projectile.DirectionX * distance;
                ContactY = projectile.Y + projectile.DirectionY * distance;
            }

            public int CompareTo(Impact other) => ProjectileId.CompareTo(other.ProjectileId);
        }
    }
}

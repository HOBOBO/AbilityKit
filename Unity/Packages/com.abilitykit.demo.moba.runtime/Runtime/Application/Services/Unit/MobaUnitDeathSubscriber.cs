using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Systems;

namespace AbilityKit.Demo.Moba.Services
{
    using AbilityKit.Demo.Moba;
    [WorldService(typeof(MobaUnitDeathSubscriber))]
    public sealed class MobaUnitDeathSubscriber : IWorldDeinitializable
    {
        private readonly AbilityKit.Triggering.Eventing.IEventBus _eventBus;
        private readonly MobaEntityManager _entities;
        private readonly IFrameTime _frameTime;

        private readonly HashSet<int> _reported = new HashSet<int>();
        private const int ParticipationWindowSeconds = 3;
        private readonly Dictionary<(int Victim, int Source), int> _participation = new();
        private IDisposable _sub;

        public MobaUnitDeathSubscriber(AbilityKit.Triggering.Eventing.IEventBus eventBus, MobaEntityManager entities,
            IFrameTime frameTime)
        {
            _eventBus = eventBus;
            _entities = entities;
            _frameTime = frameTime;

            var eid = AbilityKit.Demo.Moba.Services.TriggeringIdUtil.GetEventEid(DamagePipelineEvents.HealthCommitted);
            _sub = _eventBus != null ? _eventBus.Subscribe(new EventKey<MobaHealthChangeResult>(eid), OnHealthCommitted) : null;
        }

        private void OnHealthCommitted(MobaHealthChangeResult result)
        {
            if (result.Kind != MobaHealthChangeKind.Damage || !result.Succeeded || result.TargetActorId <= 0) return;
            if (_entities == null) return;
            if (!_entities.TryGetActorEntity(result.TargetActorId, out var e) || e == null) return;
            var heroHit = IsCompetitiveHero(e) && TryGetRivalHero(result.SourceActorId, e);
            if (!result.BecameDead)
            {
                if (heroHit)
                    _participation[(result.TargetActorId, result.SourceActorId)] = _frameTime.Frame.Value;
                return;
            }
            if (!_reported.Add(result.TargetActorId)) return;

            var credits = TakeHeroCredits(result.TargetActorId, result.SourceActorId, heroHit, e);
            PublishDie(in result);
            if (credits == null) return;
            var takedownKey = new EventKey<HeroTakedownEventPayload>(TriggeringIdUtil.GetEventEid(MobaUnitTriggering.Events.HeroTakedown));
            foreach (var participant in credits)
                _eventBus.Publish(takedownKey, new HeroTakedownEventPayload(participant, result.TargetActorId, result.SourceActorId));
        }

        private List<int> TakeHeroCredits(int victim, int killer, bool heroKill, ActorEntity target)
        {
            var credits = heroKill ? new List<int> { killer } : null;
            List<(int Victim, int Source)> consumed = null;
            var frame = _frameTime.Frame.Value;
            var window = _frameTime.DeltaTime > 0 ? (int)Math.Round(ParticipationWindowSeconds / (double)_frameTime.DeltaTime) : 0;
            foreach (var entry in _participation)
            {
                var key = entry.Key;
                if (key.Victim != victim) continue;
                (consumed ??= new()).Add(key);
                if (credits != null && key.Source != killer && frame >= entry.Value && frame - entry.Value <= window &&
                    TryGetRivalHero(key.Source, target))
                    credits.Add(key.Source);
            }
            if (consumed != null)
                foreach (var key in consumed) _participation.Remove(key);
            credits?.Sort();
            return credits;
        }

        private bool TryGetRivalHero(int actorId, ActorEntity victim) => actorId > 0 &&
            _entities.TryGetActorEntity(actorId, out var source) && IsCompetitiveHero(source) &&
            source.team.Value != victim.team.Value;

        private static bool IsCompetitiveHero(ActorEntity actor) => actor != null && actor.hasUnitSubType &&
            actor.unitSubType.Value == UnitSubType.Hero && actor.hasTeam &&
            (actor.team.Value == Team.Team1 || actor.team.Value == Team.Team2);

        internal void NotifyRemoved(int actorId)
        {
            _reported.Remove(actorId);
            var removed = new List<(int Victim, int Source)>();
            foreach (var key in _participation.Keys)
                if (key.Victim == actorId || key.Source == actorId) removed.Add(key);
            foreach (var key in removed) _participation.Remove(key);
        }

        internal (int Victim, int Source, int Frame)[] CaptureParticipation()
        {
            var records = new (int Victim, int Source, int Frame)[_participation.Count];
            var index = 0;
            foreach (var entry in _participation)
                records[index++] = (entry.Key.Victim, entry.Key.Source, entry.Value);
            Array.Sort(records);
            return records;
        }

        internal void RestoreParticipation(MobaHeroParticipationRollbackEntry[] records)
        {
            _participation.Clear();
            foreach (var record in records)
                _participation.Add((record.Victim, record.Source), record.Frame);
        }

        private void PublishDie(in MobaHealthChangeResult result)
        {
            var eventId = MobaUnitTriggering.Events.Die;
            var origin = result.Origin;
            var payload = new UnitDieEventPayload(
                actorId: result.TargetActorId,
                killerActorId: result.SourceActorId,
                damageType: result.ValueType,
                reasonKind: result.ReasonKind,
                reasonParam: result.ReasonParam,
                damageValue: result.AppliedValue,
                origin: in origin);
            if (_eventBus == null) return;
            var eid = AbilityKit.Demo.Moba.Services.TriggeringIdUtil.GetEventEid(eventId);
            _eventBus.Publish(new EventKey<UnitDieEventPayload>(eid), in payload);
            var objectKey = new EventKey<object>(eid);
            if (_eventBus.HasSubscribers(objectKey))
            {
                object boxed = payload;
                _eventBus.Publish(objectKey, in boxed);
            }
        }

        internal void NotifyRespawned(int actorId)
        {
            if (actorId > 0)
            {
                _reported.Remove(actorId);
            }
        }

        public int[] CaptureReportedDeaths()
        {
            var ids = new int[_reported.Count];
            _reported.CopyTo(ids);
            Array.Sort(ids);
            return ids;
        }

        public void RestoreReportedDeaths(int[] actorIds)
        {
            _reported.Clear();
            if (actorIds == null) return;
            foreach (var actorId in actorIds)
            {
                if (actorId <= 0 || !_reported.Add(actorId))
                    throw new InvalidOperationException("Invalid reported death snapshot.");
            }
        }

        public void OnDeinit(IWorldResolver services)
        {
            var s = _sub;
            if (s != null)
            {
                _sub = null;
                s.Dispose();
            }
        }

        public void Dispose()
        {
            _reported.Clear();
            _participation.Clear();
        }
    }
}

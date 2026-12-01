using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Game.Editor.Diagnostics;

namespace AbilityKit.Game.Editor
{
    internal sealed class BattleOfflineObjectIndex
    {
        private readonly BattleDiagnosticOfflineSession _session;
        private readonly IReadOnlyList<BattleDiagnosticRuntimeObject> _objects;
        private readonly Dictionary<long, List<BattleDiagnosticRuntimeObject>> _chains = new();
        private readonly Dictionary<BattleDiagnosticRuntimeObjectReference, List<BattleDiagnosticEvent>> _created = new();
        private readonly Dictionary<BattleDiagnosticRuntimeObjectReference, BattleDiagnosticEvent> _creation = new();
        private readonly Dictionary<BattleDiagnosticRuntimeObjectReference, List<BattleDiagnosticRuntimeObject>> _representations = new();

        internal BattleOfflineObjectIndex(BattleDiagnosticSessionSnapshot snapshot, BattleDiagnosticOfflineSession session)
        {
            _session = session;
            _objects = snapshot.Objects.Items;
            foreach (var item in _objects)
            {
                if (item.RootContextId > 0) Add(_chains, item.RootContextId, item);
                var expected = item.Kind switch
                {
                    BattleDiagnosticRuntimeObjectKind.Projectile => BattleDiagnosticActorKind.Projectile,
                    BattleDiagnosticRuntimeObjectKind.Summon => BattleDiagnosticActorKind.Summon,
                    _ => BattleDiagnosticActorKind.Unknown
                };
                if (expected == BattleDiagnosticActorKind.Unknown || item.RelatedActorId == 0) continue;
                var reference = BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, item.RelatedActorId);
                var actor = session.ResolveRelation(session.SessionInfo.Scope, in reference, BattleDebugOfflineRelations.ObjectFrame(in item)).CatalogEntry;
                if (actor.HasValue && actor.Value.ActorKind == expected)
                    Add(_representations, actor.Value.Reference, item);
            }

            var conflicting = new HashSet<BattleDiagnosticRuntimeObjectReference>();
            foreach (var item in snapshot.Events.Events)
            {
                if (item.Scope != session.SessionInfo.Scope || item.Outcome != BattleDiagnosticEventOutcome.Succeeded ||
                    !IsCreation(in item)) continue;
                var subject = session.ResolveRelation(item.Scope, item.SubjectObject, item.Frame).CatalogEntry;
                if (!subject.HasValue || subject.Value.CreatedFrame != item.Frame) continue;
                var key = subject.Value.Reference;
                if (conflicting.Contains(key)) continue;
                if (!_creation.TryAdd(key, item))
                {
                    _creation.Remove(key);
                    conflicting.Add(key);
                }
            }

            foreach (var item in _creation.Values)
            {
                var source = session.ResolveRelation(item.Scope, item.SourceActor, item.Frame).CatalogEntry;
                if (!source.HasValue) continue;
                var sourceKey = source.Value.Reference;
                Add(_created, sourceKey, item);
                if (!_representations.TryGetValue(sourceKey, out var representations)) continue;
                BattleDiagnosticRuntimeObject? representation = null;
                foreach (var candidate in representations)
                {
                    var start = BattleDebugOfflineRelations.ObjectFrame(in candidate);
                    if (item.Frame < start || candidate.DestroyedFrame >= 0 && item.Frame > candidate.DestroyedFrame) continue;
                    if (representation.HasValue)
                    {
                        representation = null;
                        break;
                    }
                    representation = candidate;
                }
                if (representation.HasValue && representation.Value.Reference != item.SubjectObject &&
                    (!_creation.TryGetValue(representation.Value.Reference, out var ownCreation) || ownCreation.Sequence != item.Sequence))
                    Add(_created, representation.Value.Reference, item);
            }
            foreach (var items in _created.Values)
                items.Sort((left, right) => left.Sequence.CompareTo(right.Sequence));
        }

        internal bool TryGetCreation(in BattleDiagnosticRuntimeObject item, out BattleDiagnosticEvent creation) =>
            _creation.TryGetValue(item.Reference, out creation);

        internal IReadOnlyList<BattleDiagnosticEvent> CreatedBy(in BattleDiagnosticRuntimeObject item) =>
            _created.TryGetValue(item.Reference, out var items) ? items : Array.Empty<BattleDiagnosticEvent>();

        internal IReadOnlyList<BattleDiagnosticRuntimeObject> Chain(in BattleDiagnosticRuntimeObject item) =>
            _chains.TryGetValue(item.RootContextId, out var items) ? items : Array.Empty<BattleDiagnosticRuntimeObject>();

        internal IReadOnlyList<BattleDiagnosticRuntimeObject> Representations(in BattleDiagnosticRuntimeObject item) =>
            _representations.TryGetValue(item.Reference, out var items) ? items : Array.Empty<BattleDiagnosticRuntimeObject>();

        internal IReadOnlyList<BattleDiagnosticRuntimeObject> Find(BattleDiagnosticRuntimeObjectFilter filter, string search)
        {
            var terms = search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var results = new List<BattleDiagnosticRuntimeObject>();
            foreach (var item in _objects)
            {
                if (!filter.Matches(in item)) continue;
                var text = $"{BattleDebugOfflineRelations.ObjectCaption(in item)} {item.RuntimeId}:{item.Generation} " +
                           $"配置 {item.DefinitionId} {BattleDebugOfflineRelations.ObjectRoute(_session, in item)}";
                if (Array.TrueForAll(terms, term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                    results.Add(item);
            }
            return results;
        }

        private static bool IsCreation(in BattleDiagnosticEvent item) => item.Kind switch
        {
            BattleDiagnosticEventKind.ProjectileSpawned => item.SubjectObject.Kind == BattleDiagnosticRuntimeObjectKind.Projectile,
            BattleDiagnosticEventKind.AreaSpawned => item.SubjectObject.Kind == BattleDiagnosticRuntimeObjectKind.Area,
            BattleDiagnosticEventKind.SummonSpawned => item.SubjectObject.Kind == BattleDiagnosticRuntimeObjectKind.Summon,
            _ => false
        };

        private static void Add<TKey, TItem>(Dictionary<TKey, List<TItem>> index, TKey key, TItem item)
        {
            if (!index.TryGetValue(key, out var items)) index.Add(key, items = new List<TItem>());
            items.Add(item);
        }
    }
}

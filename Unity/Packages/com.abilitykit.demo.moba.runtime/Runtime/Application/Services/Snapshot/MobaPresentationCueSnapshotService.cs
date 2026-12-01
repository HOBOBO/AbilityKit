using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Demo.Moba.Services
{
    [MobaSnapshotEmitter(65)]
    [WorldService(typeof(MobaPresentationCueSnapshotService))]
    public sealed class MobaPresentationCueSnapshotService : IService, IMobaSnapshotEmitter, IActiveBaselineSnapshotProvider
    {
        private readonly MobaLogicWorldRunGateService _phase;
        private readonly MobaSnapshotBuffer<MobaPresentationCueSnapshotEntry> _events = new MobaSnapshotBuffer<MobaPresentationCueSnapshotEntry>(32, 512);
        private readonly MobaActivePresentationCueStore _active = new MobaActivePresentationCueStore();
        private readonly MobaPresentationCueEntryPool _pool = new MobaPresentationCueEntryPool();
        private readonly MobaPresentationCueReplicationPolicy _replication = new MobaPresentationCueReplicationPolicy();
        private readonly MobaPresentationCuePredictionService _prediction = new MobaPresentationCuePredictionService();
        [WorldInject(required: false)] private IWorldResolver _services;
        private readonly List<MobaPresentationCueSnapshotEntry> _flightEntries = new();
        private readonly Dictionary<string, MobaPresentationCueSnapshotEntry> _reportedFlights = new(StringComparer.Ordinal);
        private readonly HashSet<string> _currentFlightKeys = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<(float Elapsed, float Remaining)>> _localBuffClocks = new(StringComparer.Ordinal);
        private readonly List<string> _endedFlightKeys = new();
        private FrameIndex _lastFrame;
        private long _sequence;
        private long _generation = 1;
        private long _worldId;
        private long _rejectedMissingStableKeyCount;
        private bool _activeBaselineRequested;

        public MobaPresentationCueSnapshotService(MobaLogicWorldRunGateService phase)
        {
            _phase = phase ?? throw new ArgumentNullException(nameof(phase));
            _lastFrame = new FrameIndex(-999999);
        }

        public IReadOnlyDictionary<string, MobaActivePresentationCue> ActiveCues => _active.Active;
        public int ActiveCueCount => _active.Count;
        public long Generation => _generation;
        public long WorldId => _worldId;
        public long RejectedMissingStableKeyCount => _rejectedMissingStableKeyCount;

        public void RequestActiveBaseline()
        {
            _activeBaselineRequested = true;
        }

        public void SetWorldIdentity(long worldId, long generation)
        {
            if (generation <= 0) throw new ArgumentOutOfRangeException(nameof(generation));
            if (_generation != generation)
            {
                _active.Clear();
                _events.ClearAndTrim();
                _reportedFlights.Clear();
                _localBuffClocks.Clear();
            }

            _worldId = worldId;
            _generation = generation;
        }

        public bool TryGetActiveCue(string key, out MobaActivePresentationCue active)
        {
            if (!_active.TryGet(key, out active)) return false;
            if (_localBuffClocks.TryGetValue(key, out var clock))
            {
                var entry = active.Entry;
                (entry.ElapsedSeconds, entry.RemainingSeconds) = clock();
                active = new MobaActivePresentationCue(active.Key, entry, active.Revision);
            }
            return true;
        }

        public bool TryGetActiveCue(in MobaPresentationCueSnapshotEntry entry, out MobaActivePresentationCue active)
        {
            return TryGetActiveCue(MobaPresentationCueKeys.GetStableKey(in entry), out active);
        }

        /// <summary>
        /// 在隔离候选的空 Buff 域装回已校验的 HUD 状态，不推进事件序列或发送生命周期事件。
        /// </summary>
        internal void RestoreLocalBuffActiveSet(IReadOnlyList<(MobaPresentationCueSnapshotEntry Entry,
            Func<(float Elapsed, float Remaining)> Clock)> entries)
        {
            foreach (var active in _active.Active.Values)
                if (active.Entry.Domain == (int)PresentationCueDomain.Buff)
                    throw new InvalidOperationException("候选的 Buff 表现域非空。");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in entries)
                if (item.Entry.Domain != (int)PresentationCueDomain.Buff || item.Clock == null ||
                    item.Entry.Lifetime != (int)PresentationCueLifetime.PersistentState ||
                    PresentationCueSemantics.Classify(item.Entry.Stage) != PresentationCueTransition.Start ||
                    string.IsNullOrWhiteSpace(item.Entry.InstanceKey) || !keys.Add(item.Entry.InstanceKey) ||
                    _active.Contains(item.Entry.InstanceKey) || _localBuffClocks.ContainsKey(item.Entry.InstanceKey))
                    throw new InvalidOperationException("候选的 Buff 活动提示重复或不属于 Buff 域。");

            foreach (var item in entries)
            {
                var entry = item.Entry;
                entry.WorldId = _worldId;
                entry.Generation = _generation;
                _active.Observe(in entry);
                _localBuffClocks.Add(entry.InstanceKey, item.Clock);
            }
        }

        internal bool HasPendingLocalCueEvents => _events.Count != 0;

        public void Report(in MobaPresentationCueSnapshotEntry entry)
        {
            var normalized = entry;
            NormalizeMetadata(ref normalized);
            if (MobaPresentationCueKeys.ResolveLifetime(in normalized) == PresentationCueLifetime.PersistentState &&
                string.IsNullOrWhiteSpace(MobaPresentationCueKeys.GetStableKey(in normalized)))
            {
                _rejectedMissingStableKeyCount++;
                return;
            }

            _replication.ApplyDefaults(ref normalized);
            _prediction.ApplyServerAuthoritativeDefaults(ref normalized);
            var change = _active.Observe(in normalized);
            if (_localBuffClocks.Count != 0 && (change == MobaPresentationCueObserveResult.Stopped ||
                (change == MobaPresentationCueObserveResult.Updated &&
                 PresentationCueSemantics.Classify(normalized.Stage) == PresentationCueTransition.Start)))
                _localBuffClocks.Remove(MobaPresentationCueKeys.GetStableKey(in normalized));

            if (_replication.ShouldReplicate(in normalized))
            {
                _events.Add(normalized);
            }
        }

        private void NormalizeMetadata(ref MobaPresentationCueSnapshotEntry entry)
        {
            if (entry.Domain == 0)
            {
                entry.Domain = (int)PresentationCueSemantics.ResolveDomain(entry.OwnerKind ?? entry.CueKind);
            }

            if (entry.Lifetime == 0)
            {
                // Resolve through the key policy so pre-P0 payloads with a
                // stable RequestKey/InstanceKey retain their old persistent
                // lifecycle semantics even when domain was not serialized.
                entry.Lifetime = (int)MobaPresentationCueKeys.ResolveLifetime(in entry);
            }

            entry.WorldId = _worldId;
            entry.Generation = _generation;
            entry.Sequence = ++_sequence;
            entry.Revision = entry.Revision > 0 ? entry.Revision : (int)Math.Min(int.MaxValue, entry.Sequence);
            if (entry.ParameterSchemaVersion == 0) entry.ParameterSchemaVersion = 1;
            if (string.IsNullOrWhiteSpace(entry.EventKey))
            {
                entry.EventKey = !string.IsNullOrWhiteSpace(entry.RequestKey)
                    ? entry.RequestKey
                    : $"event:{_worldId}:{_generation}:{entry.Sequence}";
            }
        }

        public bool TryGetActiveBaseline(out WorldStateSnapshot snapshot) =>
            BuildActiveBaseline(_lastFrame.Value, advanceSequence: true, out snapshot);

        /// <summary>
        /// 为同帧状态投影读取完整活动集，不消费帧同步事件缓冲、不推进 Cue 序列。
        /// </summary>
        public bool TryCaptureStateSyncBaseline(FrameIndex frame, out WorldStateSnapshot snapshot) =>
            BuildActiveBaseline(frame.Value, advanceSequence: false, out snapshot);

        private bool BuildActiveBaseline(int frame, bool advanceSequence, out WorldStateSnapshot snapshot)
        {
            if (!_phase.InGame)
            {
                snapshot = default;
                return false;
            }

            var entries = new List<MobaPresentationCueSnapshotEntry>(_active.Count + 1);
            var active = new List<MobaActivePresentationCue>(_active.Count);
            _active.CopyActiveTo(active);
            foreach (var item in active)
            {
                var entry = _localBuffClocks.Count != 0 && TryGetActiveCue(item.Key, out var current) ? current.Entry : item.Entry;
                if (entry.CueKind == "projectile.flight_arc") continue;
                entry.Stage = (int)MobaPresentationCueStage.Started;
                entry.SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaseline;
                entry.WorldId = _worldId;
                entry.Generation = _generation;
                entry.SourceFrame = frame;
                if (advanceSequence) entry.Sequence = ++_sequence;
                entry.Revision = item.Revision;
                entries.Add(entry);
            }

            CollectFlightEntries();
            foreach (var flight in _flightEntries)
            {
                var entry = flight;
                entry.SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaseline;
                entry.WorldId = _worldId;
                entry.Generation = _generation;
                entry.SourceFrame = frame;
                if (advanceSequence) entry.Sequence = ++_sequence;
                entries.Add(entry);
            }

            entries.Add(new MobaPresentationCueSnapshotEntry
            {
                SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaselineEnd,
                WorldId = _worldId,
                Generation = _generation,
                SourceFrame = frame,
                Sequence = advanceSequence ? ++_sequence : _sequence,
            });

            var payloadEntries = _pool.RentExact(entries.Count);
            entries.CopyTo(payloadEntries);
            var payload = MobaPresentationCueSnapshotCodec.Serialize(payloadEntries);
            _pool.Return(payloadEntries);
            snapshot = new WorldStateSnapshot(AbilityKit.Protocol.Moba.MobaOpCodes.Snapshot.PresentationCue, payload);
            return true;
        }

        public bool ConsumeActiveBaselineRequest()
        {
            if (!_activeBaselineRequested) return false;
            _activeBaselineRequested = false;
            return true;
        }

        public void ReconcileDesiredCueSet(IReadOnlyCollection<MobaPresentationCueSnapshotEntry> desired)
        {
            var incoming = new HashSet<string>(StringComparer.Ordinal);
            if (desired != null)
            {
                foreach (var item in desired)
                {
                    var entry = item;
                    NormalizeMetadata(ref entry);
                    var key = MobaPresentationCueKeys.GetStableKey(in entry);
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    incoming.Add(key);
                    _active.Observe(in entry);
                }
            }

            var removals = new List<string>();
            foreach (var key in _active.Active.Keys)
            {
                if (!incoming.Contains(key)) removals.Add(key);
            }

            foreach (var key in removals)
            {
                _active.Remove(key);
                _localBuffClocks.Remove(key);
            }
        }

        public void ReconcileDesiredCueDomain(
            PresentationCueDomain domain,
            IReadOnlyCollection<MobaPresentationCueSnapshotEntry> desired)
        {
            if (domain == PresentationCueDomain.None) return;
            var incoming = new HashSet<string>(StringComparer.Ordinal);
            if (desired != null)
            {
                foreach (var item in desired)
                {
                    var entry = item;
                    NormalizeMetadata(ref entry);
                    if (entry.Domain != (int)domain) continue;
                    var key = MobaPresentationCueKeys.GetStableKey(in entry);
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    incoming.Add(key);
                    _active.Observe(in entry);
                }
            }

            var removals = new List<string>();
            foreach (var pair in _active.Active)
            {
                var entry = pair.Value.Entry;
                var activeDomain = entry.Domain != 0
                    ? (PresentationCueDomain)entry.Domain
                    : PresentationCueSemantics.ResolveDomain(entry.OwnerKind ?? entry.CueKind);
                if (activeDomain == domain && !incoming.Contains(pair.Key)) removals.Add(pair.Key);
            }

            foreach (var key in removals)
            {
                _active.Remove(key);
                _localBuffClocks.Remove(key);
            }
        }

        public void Execute(in MobaPresentationCueSnapshotEntry entry)
        {
            var normalized = entry;
            normalized.Stage = (int)MobaPresentationCueStage.Executed;
            Report(in normalized);
        }

        public void Start(in MobaPresentationCueSnapshotEntry entry)
        {
            var normalized = entry;
            normalized.Stage = (int)MobaPresentationCueStage.Started;
            Report(in normalized);
        }

        public void Tick(in MobaPresentationCueSnapshotEntry entry, float elapsedSeconds, float remainingSeconds = 0f)
        {
            var normalized = entry;
            normalized.Stage = (int)MobaPresentationCueStage.Ticked;
            normalized.ElapsedSeconds = elapsedSeconds;
            normalized.RemainingSeconds = remainingSeconds;
            Report(in normalized);
        }

        public void Refresh(in MobaPresentationCueSnapshotEntry entry)
        {
            var normalized = entry;
            normalized.Stage = (int)MobaPresentationCueStage.Refreshed;
            Report(in normalized);
        }

        public void Remove(in MobaPresentationCueSnapshotEntry entry)
        {
            var normalized = entry;
            normalized.Stage = (int)MobaPresentationCueStage.Removed;
            Report(in normalized);
        }

        public void Complete(in MobaPresentationCueSnapshotEntry entry)
        {
            var normalized = entry;
            normalized.Stage = (int)MobaPresentationCueStage.Completed;
            Report(in normalized);
        }

        public bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot)
        {
            if (!_phase.InGame)
            {
                snapshot = default;
                return false;
            }

            if (frame.Value == _lastFrame.Value)
            {
                snapshot = default;
                return false;
            }

            _lastFrame = frame;

            ReportFlightChanges();

            for (var i = 0; i < _events.Count; i++)
            {
                var entry = _events.Items[i];
                if (entry.SourceFrame == 0) entry.SourceFrame = frame.Value;
                entry.WorldId = _worldId;
                entry.Generation = _generation;
                _events.Items[i] = entry;
            }

            var count = _events.Count;
            if (count == 0)
            {
                snapshot = default;
                return false;
            }

            var payloadEntries = _pool.RentExact(count);
            _events.DrainTo(payloadEntries);
            var payload = MobaPresentationCueSnapshotCodec.Serialize(payloadEntries);
            _pool.Return(payloadEntries);
            snapshot = new WorldStateSnapshot(AbilityKit.Protocol.Moba.MobaOpCodes.Snapshot.PresentationCue, payload);
            return true;
        }

        /// <summary>
        /// 采集时再解析弹体服务，避免触发计划装配与弹体服务互相依赖。
        /// </summary>
        private void CollectFlightEntries()
        {
            _flightEntries.Clear();
            if (_services != null && _services.TryResolve<MobaProjectileEventSnapshotService>(out var flights))
                flights.CollectFlightArcCues(_flightEntries);
        }

        private void ReportFlightChanges()
        {
            CollectFlightEntries();
            _currentFlightKeys.Clear();
            foreach (var entry in _flightEntries)
            {
                _currentFlightKeys.Add(entry.RequestKey);
                if (_reportedFlights.ContainsKey(entry.RequestKey)) continue;
                _reportedFlights.Add(entry.RequestKey, entry);
                Start(in entry);
            }

            _endedFlightKeys.Clear();
            foreach (var pair in _reportedFlights)
            {
                if (_currentFlightKeys.Contains(pair.Key)) continue;
                var entry = pair.Value;
                Remove(in entry);
                _endedFlightKeys.Add(pair.Key);
            }
            foreach (var key in _endedFlightKeys) _reportedFlights.Remove(key);
        }

        public void Dispose()
        {
            _events.ClearAndTrim();
            _active.Clear();
            _localBuffClocks.Clear();
            _pool.Clear();
            _flightEntries.Clear();
            _reportedFlights.Clear();
            _currentFlightKeys.Clear();
            _endedFlightKeys.Clear();
            _lastFrame = new FrameIndex(-999999);
            _sequence = 0;
            _rejectedMissingStableKeyCount = 0;
            _activeBaselineRequested = false;
        }
    }
}

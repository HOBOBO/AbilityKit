using System;
using System.Collections.Generic;
using System.Threading;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 战斗帧末发布的实际触发订阅，只表示已注册，不表示下一事件将执行。
    /// </summary>
    public sealed class MobaBattleTriggerRegistrationSnapshot
    {
        internal MobaBattleTriggerRegistrationSnapshot(BattleDiagnosticSessionScope scope, int frame, long revision, Registration[] rows)
        {
            Scope = scope;
            Frame = frame;
            Revision = revision;
            Rows = Array.AsReadOnly(rows);
        }

        public BattleDiagnosticSessionScope Scope { get; }
        public int Frame { get; }
        public long Revision { get; }
        public IReadOnlyList<Registration> Rows { get; }

        /// <summary>
        /// 单次注册与它的实际来源；未解析的来源保留零值，不按配置推断。
        /// </summary>
        public readonly struct Registration
        {
            internal Registration(TriggerRunner<IWorldResolver>.ActiveRegistration registration, string eventName,
                long ownerKey, int gameplayId, in MobaOwnerBoundTriggerExecutionSource source)
            {
                Entry = registration;
                EventName = eventName;
                OwnerKey = ownerKey;
                GameplayId = gameplayId;
                Source = source;
            }

            public TriggerRunner<IWorldResolver>.ActiveRegistration Entry { get; }
            public string EventName { get; }
            public long OwnerKey { get; }
            public int GameplayId { get; }
            public MobaOwnerBoundTriggerExecutionSource Source { get; }
        }
    }

    internal sealed class MobaBattleTriggerRegistrationSampler
    {
        private readonly List<TriggerRunner<IWorldResolver>.ActiveRegistration> _registrations = new();
        private readonly Dictionary<long, long> _owners = new();
        private readonly HashSet<long> _gameplayOrders = new();
        private readonly List<MobaBattleTriggerRegistrationSnapshot.Registration> _rows = new();
        private TriggerRunner<IWorldResolver> _lastRunner;
        private MobaBattleTriggerRegistrationSnapshot _snapshot;

        internal MobaBattleTriggerRegistrationSnapshot Snapshot => Volatile.Read(ref _snapshot);

        internal void Clear()
        {
            _lastRunner = null;
            Volatile.Write(ref _snapshot, null);
        }

        internal void Sample(BattleDiagnosticSessionScope scope, int frame, TriggerRunner<IWorldResolver> runner,
            TriggerPlanJsonDatabase plans, MobaTriggerPlanSubscriptionService owners,
            MobaOwnerBoundTriggerGateService gates, MobaGameplayTriggerBindingService gameplay)
        {
            var previous = Snapshot;
            var revision = runner.RegistrationRevision;
            var changed = previous == null || previous.Scope != scope || previous.Revision != revision || _lastRunner != runner;
            if (changed) runner.CopyActiveRegistrations(_registrations);
            _lastRunner = runner;
            if (owners != null) owners.CopyRegistrationOwners(_owners);
            else _owners.Clear();
            if (gameplay != null) gameplay.CopyRegistrationOrders(_gameplayOrders);
            else _gameplayOrders.Clear();
            _rows.Clear();
            for (var index = 0; index < _registrations.Count; index++)
            {
                var registration = _registrations[index];
                _owners.TryGetValue(registration.Order, out var ownerKey);
                var source = default(MobaOwnerBoundTriggerExecutionSource);
                if (ownerKey != 0) gates?.TryGetExecutionSource(ownerKey, registration.TriggerId, out source);
                var eventName = plans != null && registration.IsIntegerEvent && registration.TriggerId > 0 &&
                    plans.TryGetRecordByTriggerId(registration.TriggerId, out var record) && record.EventId == registration.EventId
                    ? record.EventName : string.Empty;
                var gameplayId = _gameplayOrders.Contains(registration.Order) ? gameplay.BoundGameplayId : 0;
                _rows.Add(new MobaBattleTriggerRegistrationSnapshot.Registration(registration, eventName, ownerKey, gameplayId, in source));
                if (changed) continue;
                var oldRow = previous.Rows[index];
                changed = oldRow.OwnerKey != ownerKey || oldRow.GameplayId != gameplayId || oldRow.EventName != eventName ||
                    !SameSource(oldRow.Source, source);
            }
            if (changed) Volatile.Write(ref _snapshot, new MobaBattleTriggerRegistrationSnapshot(scope, frame, revision, _rows.ToArray()));
        }

        private static bool SameSource(in MobaOwnerBoundTriggerExecutionSource first, in MobaOwnerBoundTriggerExecutionSource second) =>
            first.SourceActorId == second.SourceActorId && first.TargetActorId == second.TargetActorId &&
            first.SourceContextId == second.SourceContextId && first.RootContextId == second.RootContextId &&
            first.OwnerContextId == second.OwnerContextId && first.SourceConfigId == second.SourceConfigId;
    }
}

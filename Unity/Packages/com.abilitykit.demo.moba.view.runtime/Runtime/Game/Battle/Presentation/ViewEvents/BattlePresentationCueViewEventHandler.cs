using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow.Battle.Hud;
using System;
using System.Collections.Generic;
using UnityEngine;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    internal sealed class BattlePresentationCueViewEventHandler
    {
        private readonly BattlePresentationCueResolver _resolver;
        private readonly BattlePresentationCueUnityPort _port;
        private readonly Dictionary<long, ProjectileFlight> _flights = new();
        private readonly List<long> _finishedFlights = new();
        private readonly PresentationCueReconciliationController<
            BattlePresentationCueRequestKey,
            BattlePresentationCueSpawnRequest> _reconciliation = new();
        private readonly PresentationCueViewRegistry<
            BattlePresentationCueRequestKey,
            BattlePresentationCueSpawnRequest,
            EC.IEntityId> _views;
        private readonly HashSet<BattlePresentationCueRequestKey> _baselineKeys = new();
        private bool _baselineInProgress;
        private long _worldId;
        private double _renderTime;

        private sealed class ProjectileFlight
        {
            internal EC.IEntityId Handle;
            internal Transform Transform;
            internal Vector3 Position;
            internal double Time;
            internal int StopFrame = -1;
            internal int ArrivedFrame;
            internal Vector3 ArrivedPoint;
            internal double ArrivedTime;
            internal double StopObservedTime;
            internal readonly List<FlightImpact> Impacts = new();
        }

        private sealed class FlightImpact
        {
            internal int Frame;
            internal Vector3 Point;
            internal Action Play;
        }

        public long ConfirmedPredictionCount => _reconciliation.ConfirmedCount;
        public long CorrectedPredictionCount => _reconciliation.CorrectedCount;
        public long RejectedPredictionCount => _reconciliation.RejectedCount;
        public long StalePredictionUpdateCount => _reconciliation.StaleUpdateCount;
        public long DuplicatePredictionUpdateCount => _reconciliation.DuplicateUpdateCount;
        public long PredictionGenerationMismatchCount => _reconciliation.GenerationMismatchCount;
        internal long ReconciliationGeneration => _reconciliation.CurrentGeneration;
        internal bool DriveProjectileFlights { get; set; }

        public BattlePresentationCueViewEventHandler(
            EC.IECWorld world,
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode)
            : this(world, query, vfx, in vfxNode, null)
        {
        }

        internal BattlePresentationCueViewEventHandler(
            EC.IECWorld world,
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode,
            BattlePresentationCueViewEventHandlerFactory handlers)
        {
            handlers ??= new BattlePresentationCueViewEventHandlerFactory();
            _resolver = handlers.CreateResolver();
            _port = handlers.CreateViewPort(world, query, vfx, in vfxNode);
            _views = new PresentationCueViewRegistry<
                BattlePresentationCueRequestKey,
                BattlePresentationCueSpawnRequest,
                EC.IEntityId>(
                _port);
        }

        public void HandleSnapshot(PresentationCueData[] entries,
            BattleProjectileViewEventHandler projectileEvents = null, int snapshotFrame = 0)
        {
            if (entries == null || entries.Length == 0) return;

            var first = entries[0];
            if (first.WorldId != 0 && _worldId != 0 && first.WorldId != _worldId)
            {
                BeginReconciliationGeneration(_reconciliation.CurrentGeneration + 1);
            }
            if (first.WorldId != 0) _worldId = first.WorldId;
            if (first.Generation > _reconciliation.CurrentGeneration)
            {
                BeginReconciliationGeneration(first.Generation);
            }
            else if (first.Generation > 0 && first.Generation < _reconciliation.CurrentGeneration)
            {
                return;
            }

            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].SnapshotKind == PresentationCueSnapshotKind.ActiveBaseline)
                {
                    if (!_baselineInProgress)
                    {
                        _baselineInProgress = true;
                        _baselineKeys.Clear();
                        ResetPendingFlightImpacts();
                        _reconciliation.BeginAuthoritativeSnapshot(
                            entries[i].Generation > 0 ? entries[i].Generation : _reconciliation.CurrentGeneration);
                    }
                    var key = BattlePresentationCueRequestKey.From(in entries[i]);
                    if (!key.IsEmpty) _baselineKeys.Add(key);
                }

                if (entries[i].SnapshotKind == PresentationCueSnapshotKind.ActiveBaselineEnd)
                {
                    if (!_baselineInProgress)
                    {
                        _reconciliation.BeginAuthoritativeSnapshot(_reconciliation.CurrentGeneration);
                        _baselineKeys.Clear();
                        ResetPendingFlightImpacts();
                    }
                    _baselineInProgress = false;
                    _reconciliation.ReconcileActiveSet(_baselineKeys);
                    _views.ReconcileActiveSet(_baselineKeys);
                    _baselineKeys.Clear();
                    continue;
                }

                HandleSnapshotEntry(entries[i], projectileEvents, snapshotFrame);
            }

        }

        private void HandleSnapshotEntry(in PresentationCueData data,
            BattleProjectileViewEventHandler projectileEvents, int snapshotFrame)
        {
            var decision = ResolveDecision(in data);
            var frame = data.SourceFrame > 0 ? data.SourceFrame : snapshotFrame;
            if (data.Domain == PresentationCueDomain.Projectile && data.Stage == PresentationCueStage.Executed &&
                HasProjectileFlight(data.InstanceId) &&
                decision.Kind == BattlePresentationCueDecisionKind.EmitTransient && decision.SpawnRequest.HasExplicitPosition)
            {
                var payload = decision.SpawnRequest;
                var point = payload.ExplicitPosition;
                var copy = data;
                if (TryQueueImpact(data.InstanceId, frame, new Vector3(point.X, point.Y, point.Z),
                    () => ApplySnapshotEntry(in copy, in decision, projectileEvents, frame))) return;
            }
            ApplySnapshotEntry(in data, in decision, projectileEvents, frame);
        }

        private void ApplySnapshotEntry(in PresentationCueData data, in BattlePresentationCueDecision decision,
            BattleProjectileViewEventHandler projectileEvents, int frame)
        {
            var update = BattlePresentationCueReconciliationMapper.CreateUpdate(
                in data,
                in decision,
                _reconciliation.CurrentGeneration);
            var reconciliation = _reconciliation.Process(in update);
            var isProjectileImpact = projectileEvents != null && reconciliation.Accepted &&
                reconciliation.Command == PresentationCueCommandKind.EmitTransient &&
                data.Domain == PresentationCueDomain.Projectile && data.Stage == PresentationCueStage.Executed;
            var payload = reconciliation.Payload;
            if (isProjectileImpact && projectileEvents.TryPairCueImpact(data.InstanceId, frame, in payload)) return;
            if (_views.Apply(in reconciliation) && isProjectileImpact)
                projectileEvents.RecordCueImpact(data.InstanceId, frame, in payload);
        }

        internal void RegisterProjectileFlight(long projectileId, EC.IEntityId handle, Transform transform)
        {
            if (_flights.TryGetValue(projectileId, out var previous))
            {
                if (previous.Handle.Equals(handle)) return;
                _port.DestroyImmediately(previous.Handle);
            }
            _flights[projectileId] = new ProjectileFlight
            {
                Handle = handle, Transform = transform, Position = transform.position, Time = _renderTime
            };
        }

        internal void FinishProjectileFlight(long projectileId, int frame)
        {
            if (_flights.TryGetValue(projectileId, out var flight) && flight.StopFrame < 0)
            {
                flight.StopFrame = Math.Max(0, frame);
                flight.StopObservedTime = _renderTime;
            }
        }

        internal bool HasProjectileFlight(long projectileId) => _flights.ContainsKey(projectileId);

        internal bool TryQueueImpact(long projectileId, int frame, Vector3 point, Action play)
        {
            if (frame <= 0 || !_flights.TryGetValue(projectileId, out var flight) ||
                frame < flight.ArrivedFrame || (frame == flight.ArrivedFrame && point.Equals(flight.ArrivedPoint)) ||
                !_port.IsAlive(flight.Handle)) return false;
            var index = 0;
            for (; index < flight.Impacts.Count; index++)
            {
                var pending = flight.Impacts[index];
                if (pending.Frame > frame) break;
                if (pending.Frame != frame || !pending.Point.Equals(point)) continue;
                pending.Play += play;
                return true;
            }
            flight.Impacts.Insert(index, new FlightImpact { Frame = frame, Point = point, Play = play });
            return true;
        }

        internal void TickProjectileFlights(double renderTime, double tickSeconds)
        {
            _renderTime = renderTime;
            foreach (var pair in _flights)
            {
                var flight = pair.Value;
                if (!_port.IsAlive(flight.Handle) || flight.Transform == null)
                {
                    foreach (var impact in flight.Impacts) impact.Play();
                    _finishedFlights.Add(pair.Key);
                    continue;
                }

                if (flight.Impacts.Count == 0)
                {
                    if (flight.StopFrame >= 0 && renderTime + 0.000001d >=
                        Math.Max(flight.StopFrame * tickSeconds, flight.StopObservedTime + tickSeconds))
                    {
                        _port.DestroyImmediately(flight.Handle);
                        _finishedFlights.Add(pair.Key);
                        continue;
                    }
                    if (flight.ArrivedFrame > 0 && renderTime < flight.ArrivedTime + tickSeconds)
                    {
                        var blend = Mathf.Clamp01((float)((renderTime - flight.ArrivedTime) / tickSeconds));
                        flight.Transform.position = Vector3.Lerp(flight.ArrivedPoint, flight.Transform.position, blend);
                    }
                    flight.Time = renderTime;
                    flight.Position = flight.Transform.position;
                    continue;
                }

                /*
                 * 碰撞点是这一段插值的结束点。投影先消失也能补完最后一段；
                 * 事件迟到时从上一次实际显示的位置平滑接到命中点。
                 */
                var next = flight.Impacts[0];
                var end = Math.Max(next.Frame * tickSeconds, flight.Time + tickSeconds);
                var progress = Mathf.Clamp01((float)((renderTime - flight.Time) / (end - flight.Time)));
                flight.Transform.position = Vector3.Lerp(flight.Position, next.Point, progress);
                if (progress < 0.999999f) continue;

                flight.Transform.position = next.Point;
                flight.Position = next.Point;
                flight.Time = renderTime;
                flight.ArrivedFrame = next.Frame;
                flight.ArrivedPoint = next.Point;
                flight.ArrivedTime = renderTime;
                flight.Impacts.RemoveAt(0);
                next.Play();
            }
            foreach (var id in _finishedFlights) _flights.Remove(id);
            _finishedFlights.Clear();
        }

        internal void ResetPendingFlightImpacts()
        {
            foreach (var flight in _flights.Values)
            {
                flight.Impacts.Clear();
                flight.ArrivedFrame = 0;
            }
        }

        private void ClearProjectileFlights()
        {
            foreach (var flight in _flights.Values) _port.DestroyImmediately(flight.Handle);
            _flights.Clear();
        }

        private BattlePresentationCueDecision ResolveDecision(in PresentationCueData data)
        {
            if (data.Domain != PresentationCueDomain.Tag ||
                !BattleHudStatusCueFilter.TryResolveTagVfx(in data, out var vfxId, out var durationMs))
                return _resolver.Resolve(in data);

            var requestKey = BattlePresentationCueRequestKey.From(in data);
            if (requestKey.IsEmpty) return BattlePresentationCueDecision.None;
            if (data.PredictionState == PresentationCuePredictionState.Rejected ||
                BattlePresentationCueResolver.ShouldStop(data.Stage))
                return new BattlePresentationCueDecision(BattlePresentationCueDecisionKind.Stop, requestKey, default);
            if (!BattlePresentationCueResolver.ShouldStart(data.Stage) &&
                !BattlePresentationCueResolver.ShouldKeepActive(data.Stage))
                return BattlePresentationCueDecision.None;

            var spawn = BattlePresentationCueResolver.CreateSpawnRequest(
                requestKey, in data, vfxId, durationMs);
            return spawn.IsEmpty
                ? BattlePresentationCueDecision.None
                : new BattlePresentationCueDecision(BattlePresentationCueDecisionKind.Play, requestKey, spawn);
        }

        internal bool BeginReconciliationGeneration(long generation)
        {
            if (generation <= _reconciliation.CurrentGeneration) return false;

            ClearProjectileFlights();
            _views.Clear();
            _baselineKeys.Clear();
            _baselineInProgress = false;
            return _reconciliation.BeginGeneration(generation).Applied;
        }

        public void Clear()
        {
            _baselineInProgress = false;
            _baselineKeys.Clear();
            BeginReconciliationGeneration(_reconciliation.CurrentGeneration + 1);
        }

        internal void ResetForAuthoritativeBaseline()
        {
            _baselineInProgress = false;
            _baselineKeys.Clear();
            ClearProjectileFlights();
            _views.Clear();
            _reconciliation.BeginAuthoritativeSnapshot(_reconciliation.CurrentGeneration);
        }

        internal bool TryGetActiveEntityId(
            BattlePresentationCueRequestKey requestKey,
            out EC.IEntityId entityId)
        {
            return _views.TryGetHandle(requestKey, out entityId);
        }
    }

    internal sealed class BattlePresentationCueViewEventHandlerFactory
    {
        public BattlePresentationCueResolver CreateResolver()
        {
            return new BattlePresentationCueResolver();
        }

        public BattlePresentationCueVfxSpawner CreateSpawner(
            EC.IECWorld world,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode)
        {
            return new BattlePresentationCueVfxSpawner(world, vfx, in vfxNode);
        }

        public BattlePresentationCueUnityPort CreateViewPort(
            EC.IECWorld world,
            IBattleEntityQuery query,
            BattleVfxManager vfx,
            in EC.IEntity vfxNode)
        {
            return new BattlePresentationCueUnityPort(
                query,
                CreateSpawner(world, vfx, in vfxNode));
        }
    }
}

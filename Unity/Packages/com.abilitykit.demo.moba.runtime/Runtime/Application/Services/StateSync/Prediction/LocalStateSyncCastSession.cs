using System;
using System.Collections.Generic;
using System.Diagnostics;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 候选可选的恢复阶段诊断；只统计本线程，不参与恢复资格、快照或重演。
    /// </summary>
    internal interface ILocalStateSyncRestoreDiagnostics
    {
        bool MeasureRestore { get; set; }
        (long WorldCreate, long Assemble, long Import, long AllocatedBytes)? RestoreTiming { get; }
    }

    /// <summary>
    /// 离线施法的会话与角色生命周期；不从移动证明、事件水位或帧同步标识推导。
    /// </summary>
    internal readonly struct LocalStateSyncCastScope
    {
        internal readonly int Generation, ActorId, EntityVersion;
        internal readonly ulong WorldId, PlayerId;
        internal readonly Guid Stream, InputGeneration;

        internal bool AllowsActorReplacement(in LocalStateSyncCastScope next) =>
            Generation == next.Generation && WorldId == next.WorldId && Stream == next.Stream &&
            InputGeneration == next.InputGeneration && PlayerId == next.PlayerId &&
            next.ActorId > ActorId && next.EntityVersion == 1;

        /// <summary>
        /// 换人名单仍属旧输入代，只有指定新代的完整零水位基线能接管输入。
        /// </summary>
        internal bool AcceptsReplacementBaseline(in LocalStateSyncCastScope proof, Guid producer,
            bool fullSnapshot, long terminalThrough) =>
            fullSnapshot && terminalThrough == 0 && producer != Guid.Empty && producer != InputGeneration &&
            proof.InputGeneration == producer && Generation == proof.Generation && WorldId == proof.WorldId &&
            Stream == proof.Stream && PlayerId == proof.PlayerId && ActorId == proof.ActorId &&
            EntityVersion == proof.EntityVersion;

        internal LocalStateSyncCastScope(int generation, ulong worldId, Guid stream, Guid inputGeneration,
            ulong playerId, int actorId, int entityVersion)
        {
            if (generation <= 0 || worldId == 0 || stream == Guid.Empty || inputGeneration == Guid.Empty ||
                playerId == 0 || actorId <= 0 || entityVersion <= 0)
                throw new ArgumentException("本地施法需要完整的会话和角色身份。");
            Generation = generation;
            WorldId = worldId;
            Stream = stream;
            InputGeneration = inputGeneration;
            PlayerId = playerId;
            ActorId = actorId;
            EntityVersion = entityVersion;
        }

        internal bool Matches(in LocalStateSyncCastScope other) => Generation == other.Generation &&
            WorldId == other.WorldId && Stream == other.Stream && InputGeneration == other.InputGeneration &&
            PlayerId == other.PlayerId && ActorId == other.ActorId && EntityVersion == other.EntityVersion;
    }

    /// <summary>
    /// 锚定到同一次权威提交，修订仅用于绑定，不代表输入终结。
    /// </summary>
    internal readonly struct LocalStateSyncCastStamp
    {
        internal readonly LocalStateSyncCastScope Scope;
        internal readonly int Tick;
        internal readonly long Revision;

        internal LocalStateSyncCastStamp(in LocalStateSyncCastScope scope, int tick, long revision)
        {
            Scope = scope;
            Tick = tick;
            Revision = revision;
        }

        internal bool Matches(in LocalStateSyncCastStamp other) => Tick == other.Tick &&
            Revision == other.Revision && Scope.Matches(in other.Scope);
    }

    /// <summary>
    /// 配方的类型化施法截面与权威观测；不得包含活动世界或管线引用。
    /// </summary>
    internal readonly struct LocalStateSyncCastAnchor<TAnchor, TObservation>
    {
        internal readonly LocalStateSyncCastStamp Stamp;
        internal readonly TAnchor State;
        internal readonly TObservation Observation;

        internal LocalStateSyncCastAnchor(in LocalStateSyncCastStamp stamp, TAnchor state, TObservation observation)
        {
            Stamp = stamp;
            State = state;
            Observation = observation;
        }
    }

    /// <summary>
    /// 离线权威端对已结算的连续输入前缀出具的证明，不包含逐条施法结果。
    /// </summary>
    internal readonly struct LocalStateSyncCastTerminalProof
    {
        internal readonly LocalStateSyncCastStamp Stamp;
        internal readonly long Through;

        internal LocalStateSyncCastTerminalProof(in LocalStateSyncCastStamp stamp, long through)
        {
            Stamp = stamp;
            Through = through;
        }
    }

    /// <summary>
    /// 隔离的玩法执行域；每个工厂实例独立拥有状态，返回脱离运行对象的观测。
    /// </summary>
    internal interface ILocalStateSyncCastWorld<TAnchor, TObservation> : IDisposable
    {
        void Restore(TAnchor anchor);
        bool TryStep(int tick, SkillInputEvent? input, out string rejection);
        TObservation Read();
    }

    internal enum LocalStateSyncCastResult { Ignored, AuthorityOnly, CandidateFailed, Published, Deferred }

    /// <summary>
    /// 最近一次有效提交的恢复、清理失败阶段或证明缺口；仅供诊断，不参与准入。
    /// 领域内具体不支持项仍由原异常说明，不能从阶段推断恢复资格。
    /// </summary>
    internal enum LocalStateSyncCastRecoveryFailure
    {
        None,
        TerminalProof,
        PreviousWorldRelease,
        HistoryWindow,
        PendingInputBeforeBaseline,
        InputFreeReplayRequired,
        MissingReplayTick,
        InputBarrier,
        PredictionPaused,
        CandidateCreation,
        CandidateRestore,
        RemoteLifetime,
        Replay,
        ReplayValidation,
        Observation,
        PublishedWorldRelease,
    }

    /// <summary>
    /// 本地权威伤害事件；序号只属于本事件流，与快照和输入序号无关。
    /// </summary>
    internal readonly struct LocalStateSyncConfirmedDamage
    {
        internal readonly Guid Stream;
        internal readonly long Sequence;
        internal readonly int SourceTick, TargetVersion;
        internal readonly DamageEventData Damage;

        internal LocalStateSyncConfirmedDamage(Guid stream, long sequence, int sourceTick, int targetVersion, in DamageEventData damage)
        {
            Stream = stream;
            Sequence = sequence;
            SourceTick = sourceTick;
            TargetVersion = targetVersion;
            Damage = damage;
        }
    }

    /// <summary>
    /// 离线有序事件入口。跨代或未来事件不消费；已提交但目标已换代的事件只前移事件游标。
    /// </summary>
    internal sealed class LocalStateSyncConfirmedDamageDelivery
    {
        private readonly Guid _stream;
        private readonly Func<int, int, bool> _matchesAuthorityLifetime;
        private readonly Action<DamageEventData> _present;
        private long _through;

        internal LocalStateSyncConfirmedDamageDelivery(Guid stream, Func<int, int, bool> matchesAuthorityLifetime,
            Action<DamageEventData> present)
        {
            if (stream == Guid.Empty) throw new ArgumentException("本地确认伤害需要独立事件流。", nameof(stream));
            _stream = stream;
            _matchesAuthorityLifetime = matchesAuthorityLifetime ?? throw new ArgumentNullException(nameof(matchesAuthorityLifetime));
            _present = present ?? throw new ArgumentNullException(nameof(present));
        }

        internal bool TryConsume(int committedTick, in LocalStateSyncConfirmedDamage entry)
        {
            if (entry.Stream != _stream || entry.Sequence <= _through || entry.Sequence - _through != 1 ||
                entry.SourceTick < 0 || entry.SourceTick > committedTick || entry.TargetVersion <= 0 ||
                entry.Damage.TargetId <= 0 || entry.Damage.Kind is not (DamageEventKind.Damage or DamageEventKind.Heal) ||
                float.IsNaN(entry.Damage.Value) || float.IsInfinity(entry.Damage.Value)) return false;

            var matches = _matchesAuthorityLifetime(entry.Damage.TargetId, entry.TargetVersion);
            _through = entry.Sequence;
            if (matches) _present(entry.Damage);
            return true;
        }
    }

    internal interface ILocalStateSyncMovementWorld
    {
        bool TryStepMovement(int tick, in MobaActorIntent intent, out string rejection);
    }

    /// <summary>
    /// 由恢复单元验证空输入追平后的约束；会话不读取领域状态。
    /// </summary>
    internal interface ILocalStateSyncPostReplayValidation
    {
        void ValidateInputFreeReplay();
    }

    /// <summary>
    /// 本地固定名单候选的远端持续方向入口；不分发玩家命令。
    /// </summary>
    internal interface ILocalStateSyncRemoteDirectionWorld
    {
        bool TryReadRemotePose(int actorId, int version, out Vec3 position, out Quat rotation);
        bool TrySetRemoteDirection(int actorId, int version, float dx, float dz);
    }

    /// <summary>
    /// 宿主挂起候选时保留同代输入历史，不接触领域截面。
    /// </summary>
    internal interface ILocalStateSyncCastSession : IDisposable
    {
        void Suspend();
    }

    /// <summary>
    /// 每 Tick 封存有界有序的 Press／方向移动批次，包含显式空 Tick；候选追平后才接管。
    /// 不输出半程候选，也不重发游戏输入；名单投递可保留旧预测直到候选追平。
    /// </summary>
    internal sealed class LocalStateSyncCastSession<TAnchor, TObservation> : ILocalStateSyncCastSession
    {
        private const int HistoryLimit = 32;
        private const int PendingLimit = 64;
        private bool _experimentPausedHolds;
        internal bool PausedHoldExperimentEnabled => _experimentPausedHolds;
        internal int PausedHoldPublications { get; private set; }
        internal string PausedHoldDecision { get; private set; }
        internal long PausedHoldSequence { get; private set; }
        internal long PausedHoldRevision { get; private set; }

        internal void EnablePausedHoldExperiment()
        {
            if (_disposed || HasBaseline || !MovementEnabled)
                throw new InvalidOperationException("同向暂停恢复实验只能在移动会话首次基线前启用。");
            _experimentPausedHolds = true;
        }
        internal const int RemoteDirectionHorizon = 2;
        private readonly Func<ILocalStateSyncCastWorld<TAnchor, TObservation>> _create;
        private readonly SortedDictionary<int, LocalStateSyncTickInputs> _history = new();
        private readonly List<(int Tick, long Sequence, LocalStateSyncInputBarrier Barrier, LocalStateSyncTickInputs Directions)> _pending = new();
        private ILocalStateSyncCastWorld<TAnchor, TObservation> _published;
        private TObservation _authority;
        private TObservation _observation;
        private bool _disposed;
        private bool _steppingPublishedWorld;
        private long _predictionEpoch;
        private LocalStateSyncCastAnchor<TAnchor, TObservation>? _deferred;
        internal bool DeferNetworkCandidate { get; set; }
        internal long? DeferredRevision => _deferred?.Stamp.Revision;
        private long _revision;
        private long _lastInput;
        private int _remoteActorId, _remoteVersion;
        private SortedList<int, (float X, float Z)> _remoteDirections;
        private bool _hasPublishedRemoteDirection;

        internal LocalStateSyncCastSession(in LocalStateSyncCastScope scope,
            Func<ILocalStateSyncCastWorld<TAnchor, TObservation>> create, bool movementEnabled = false, int projectileMask = 0,
            bool experimentPausedHolds = false)
        {
            Scope = scope;
            _create = create ?? throw new ArgumentNullException(nameof(create));
            MovementEnabled = movementEnabled;
            _experimentPausedHolds = movementEnabled && experimentPausedHolds;
            ProjectileMask = projectileMask;
        }

        internal LocalStateSyncCastScope Scope { get; }
        internal ILocalStateSyncCastWorld<TAnchor, TObservation> PublishedWorld
        {
            get
            {
                UsageTrace?.Record("WorldRead", ClockTick);
                return _published;
            }
        }
        internal bool HasBaseline => _revision > 0;
        internal long AuthorityRevision => _revision;
        internal bool MovementEnabled { get; }
        internal int ProjectileMask { get; }
        internal int AuthorityTick { get; private set; }
        internal int ClockTick { get; private set; }
        internal int PublishedTick => _published != null ? ClockTick : AuthorityTick;
        internal int PendingCount => _pending.Count;
        internal int RemainingInputCapacity => PendingLimit - _pending.Count;
        internal int RetainedTickCount => _history.Count;
        internal long TerminalThrough { get; private set; }
        internal long LastInputSequence => _lastInput;
        internal bool HasInputBarrier => _pending.Exists(input => input.Barrier != LocalStateSyncInputBarrier.None);
        internal bool HasPrediction => _published != null;
        internal long PublishedRevision { get; private set; }
        internal TObservation Observation
        {
            get
            {
                UsageTrace?.Record("ObservationRead", ClockTick);
                return _observation;
            }
        }

        /// <summary>
        /// 仅隔离实验装配。按发布时的修订号追踪当前候选，后续提交不能改写旧候选的归属。
        /// 退役指撤下发布引用，不代表释放已成功；恢复期间的追平不计作发布后推进。
        /// </summary>
        internal sealed class CandidateUsageTrace
        {
            internal readonly List<(long Snapshot, string Kind, int Tick, long Timestamp)> Events = new();
            internal readonly List<(long Snapshot, string Kind, long Sequence, int OriginalTick, int Tick,
                long TerminalThrough, float MoveX, float MoveZ, bool Rejected, long Timestamp)> Movements = new();
            private long _active;

            internal void TraceMoves(long snapshot, string kind, IReadOnlyList<LocalStateSyncTickCommand> commands,
                int tick, long terminalThrough, bool rejected = false)
            {
                for (var index = 0; index < commands.Count; index++)
                {
                    var command = commands[index];
                    if (command.Move is { } move)
                        Movements.Add((snapshot, kind, command.Sequence, command.Tick, tick, terminalThrough,
                            move.MoveX, move.MoveZ, rejected, Stopwatch.GetTimestamp()));
                }
            }

            internal void TraceTerminal(long revision, int tick, long through) =>
                Movements.Add((revision, "Terminal", 0, 0, tick, through, 0, 0, false, Stopwatch.GetTimestamp()));

            internal void Publish(long revision, int tick)
            {
                Retire(tick);
                _active = revision;
                Record("Published", tick);
            }

            internal void Record(string kind, int tick)
            {
                if (_active > 0) Events.Add((_active, kind, tick, Stopwatch.GetTimestamp()));
            }

            internal void Retire(int tick)
            {
                Record("Retired", tick);
                _active = 0;
            }
        }

        internal CandidateUsageTrace UsageTrace { get; set; }
        internal string LastInputRejection { get; private set; }
        internal Exception LastCandidateFailure { get; private set; }
        internal LocalStateSyncCastRecoveryFailure LastRecoveryFailure { get; private set; }

        /// <summary>
        /// 仅本地诊断启用；记录一次成功发布的导入（含创建）、追帧、发布和旧候选释放时长。
        /// Create 是 Restore 的子区间，Release 独立计量；不参与发布决策，也不代表完整网络处理耗时。
        /// </summary>
        internal bool MeasureRecovery { get; set; }
        internal bool CaptureRecoveryEvidence { get; set; }
        internal RecoveryEvidence LastRecoveryEvidence { get; private set; }

        /// <summary>
        /// 只观察一次已发布的恢复，不作为候选世界的准入条件。
        /// 账本对账只覆盖普通的原 Tick 重演，不解释已有的方向重基准或暂停恢复配方。
        /// </summary>
        internal sealed class RecoveryEvidence
        {
            internal RecoveryEvidence(long revision, int baselineTick, int targetTick, long terminalThrough,
                TObservation authority, TObservation imported, bool importObserved,
                IReadOnlyList<(int Tick, long Sequence)> expectedInputs)
            {
                Revision = revision;
                BaselineTick = baselineTick;
                TargetTick = targetTick;
                TerminalThrough = terminalThrough;
                Authority = authority;
                Imported = imported;
                ImportObserved = importObserved;
                ExpectedInputs = expectedInputs;
            }

            internal long Revision { get; }
            internal int BaselineTick { get; }
            internal int TargetTick { get; }
            internal long TerminalThrough { get; }
            internal TObservation Authority { get; }
            internal TObservation Imported { get; }
            internal bool ImportObserved { get; }
            internal IReadOnlyList<(int Tick, long Sequence)> ExpectedInputs { get; }

            internal string CompareImport(Func<int, TObservation, TObservation, bool?> compare)
            {
                if (!ImportObserved || compare == null) return "NotComparable";
                return compare(BaselineTick, Authority, Imported) switch
                {
                    true => "Matched",
                    false => "Different",
                    null => "NotComparable"
                };
            }

            internal (string Status, int? Tick, long? ExpectedSequence, long? ActualSequence) CompareLedger(
                IReadOnlyList<(int Tick, long? Input, TObservation State, string Rejection,
                    IReadOnlyList<LocalStateSyncTickCommand> Commands)> steps)
            {
                if (ExpectedInputs == null || steps.Count != TargetTick - BaselineTick)
                    return ("NotComparable", null, null, null);
                var expectedIndex = 0;
                var tick = BaselineTick;
                foreach (var step in steps)
                {
                    if (step.Tick != ++tick) return ("NotComparable", tick, null, null);
                    foreach (var command in step.Commands)
                    {
                        var expected = expectedIndex < ExpectedInputs.Count ? ExpectedInputs[expectedIndex] : ((int, long)?)null;
                        if (expected is not { } input || input.Item1 != tick || command.Tick != tick || input.Item2 != command.Sequence)
                            return ("Different", tick, expected?.Item2, command.Sequence);
                        expectedIndex++;
                    }
                    if (expectedIndex < ExpectedInputs.Count && ExpectedInputs[expectedIndex].Tick == tick)
                        return ("Different", tick, ExpectedInputs[expectedIndex].Sequence, null);
                }
                return expectedIndex == ExpectedInputs.Count ? ("Matched", null, null, null) :
                    ("Different", ExpectedInputs[expectedIndex].Tick, ExpectedInputs[expectedIndex].Sequence, null);
            }

            internal (string Status, string Reason, int Ticks, int MatchedTicks, int? FirstDifferentTick,
                int? FirstUncomparableTick) CompareReplay(
                IReadOnlyList<(int Tick, long? Input, TObservation State, string Rejection,
                    IReadOnlyList<LocalStateSyncTickCommand> Commands)> steps, Func<int, TObservation, bool?> compareIndependent)
            {
                if (steps.Count == 0 && TargetTick == BaselineTick)
                    return ("NotRequired", "NoReplayWindow", 0, 0, null, null);
                var ledger = CompareLedger(steps);
                if (ledger.Status != "Matched")
                    return ("NotVerified", "InputLedgerNotMatched", steps.Count, 0, null, ledger.Tick);
                if (compareIndependent == null)
                    return ("NotVerified", "NoIndependentReference", steps.Count, 0, null, null);
                var matchedTicks = 0;
                int? firstMissing = null, firstDifferent = null;
                foreach (var step in steps)
                {
                    var matched = compareIndependent(step.Tick, step.State);
                    if (!matched.HasValue) firstMissing ??= step.Tick;
                    else if (!matched.Value) firstDifferent ??= step.Tick;
                    else matchedTicks++;
                }
                if (firstDifferent.HasValue)
                    return ("Different", "IndependentObservationDifferent", steps.Count, matchedTicks, firstDifferent, firstMissing);
                return firstMissing.HasValue
                    ? ("NotComparable", "IncompleteIndependentReference", steps.Count, matchedTicks, null, firstMissing)
                    : ("Matched", "IndependentObservationsMatched", steps.Count, matchedTicks, null, null);
            }
        }
        internal (long Restore, long Replay, int ReplayTicks, long Publish, long Create, long Release)? LastRecoveryTiming { get; private set; }
        internal (long WorldCreate, long Assemble, long Import, long AllocatedBytes)? LastRestoreTiming { get; private set; }
        /// <summary>
        /// 每个重演 Tick 的完整命令和观测；Input 保留该 Tick 首条序号的旧诊断投影，数量以 Commands 为准。
        /// </summary>
        internal IReadOnlyList<(int Tick, long? Input, TObservation State, string Rejection, IReadOnlyList<LocalStateSyncTickCommand> Commands)> LastReplay { get; private set; } =
            Array.Empty<(int, long?, TObservation, string, IReadOnlyList<LocalStateSyncTickCommand>)>();

        /// <summary>
        /// 只在首次提交前为本地配方启用一个固定远端生命周期；默认禁用。
        /// </summary>
        internal bool EnableRemoteDirection(int actorId, int version)
        {
            if (_disposed || HasBaseline || _remoteDirections != null || actorId <= 0 || actorId == Scope.ActorId || version <= 0)
                return false;
            _remoteActorId = actorId;
            _remoteVersion = version;
            _remoteDirections = new SortedList<int, (float, float)>();
            return true;
        }

        /// <summary>
        /// 封存按生效 Tick 定址的本地权威观测；重复不延寿，也不覆盖同 Tick 的事实。
        /// </summary>
        internal bool ObserveRemoteDirection(in LocalStateSyncCastScope scope, int actorId, int version, int tick, float dx, float dz)
        {
            if (_disposed || _remoteDirections == null || !Scope.Matches(in scope) || actorId != _remoteActorId ||
                version != _remoteVersion || tick < AuthorityTick || tick < ClockTick - HistoryLimit ||
                (long)tick > (long)ClockTick + HistoryLimit || !(Math.Abs(dx) <= 1f && Math.Abs(dz) <= 1f)) return false;
            if (_remoteDirections.TryGetValue(tick, out var previous)) return previous == (dx, dz);
            if (_hasPublishedRemoteDirection && tick <= ClockTick &&
                (!TryResolveRemoteDirection(tick, out var applied) || applied != (dx, dz)))
                _hasPublishedRemoteDirection = false;
            _remoteDirections.Add(tick, (dx, dz));
            return true;
        }

        /// <summary>
        /// 只交付已发布 Tick 内未超期的预测姿态；失败时由调用方使用权威视图。
        /// </summary>
        internal bool TryReadRemotePrediction(out Vec3 position, out Quat rotation)
        {
            position = default;
            rotation = default;
            return _remoteDirections != null && _published is ILocalStateSyncRemoteDirectionWorld world &&
                _hasPublishedRemoteDirection && world.TryReadRemotePose(_remoteActorId, _remoteVersion, out position, out rotation);
        }

        private bool TryResolveRemoteDirection(int tick, out (float X, float Z) direction)
        {
            direction = default;
            if (_remoteDirections == null) return false;
            for (var index = _remoteDirections.Count - 1; index >= 0; index--)
            {
                var observedTick = _remoteDirections.Keys[index];
                if (observedTick > tick) continue;
                if (tick - observedTick > RemoteDirectionHorizon) return false;
                direction = _remoteDirections.Values[index];
                return true;
            }
            return false;
        }

        internal bool Advance(int tick, SkillInputEvent? newInput)
        {
            var scope = Scope;
            if (newInput is not { } press)
                return AdvanceBatch(in scope, tick, Array.Empty<LocalStateSyncTickCommand>());
            /* 旧离线入口允许省略版本；显式版本仍须匹配当前生命周期。 */
            return AdvanceBatch(in scope, tick, new[] { new LocalStateSyncTickCommand(in press,
                press.EntityVersion == 0 ? scope.EntityVersion : press.EntityVersion) });
        }

        internal bool AdvanceMovement(int tick, long sequence, float dx, float dz)
        {
            var scope = Scope;
            return AdvanceBatch(in scope, tick, new[] {
                new LocalStateSyncTickCommand(tick, sequence, scope.EntityVersion, dx, dz) });
        }

        internal bool AdvanceBatch(in LocalStateSyncCastScope scope, int tick,
            IReadOnlyList<LocalStateSyncTickCommand> commands)
        {
            if (_disposed || _steppingPublishedWorld || _revision == 0 || tick <= ClockTick || tick - ClockTick != 1 ||
                !Scope.Matches(in scope) || commands == null || commands.Count > PendingLimit - _pending.Count ||
                !LocalStateSyncTickInputs.TrySeal(in scope, tick, commands, _lastInput, MovementEnabled, out var input))
                return false;
            var directions = input.IsDirectionOnly ? input : null;
            _deferred = null;
            foreach (var command in input)
            {
                _pending.Add((tick, command.Sequence, command.Barrier, directions));
                _lastInput = command.Sequence;
            }
            _history.Add(tick, input);
            UsageTrace?.TraceMoves(_revision, "Submitted", input, tick, TerminalThrough);
            _history.Remove(tick - HistoryLimit);
            ClockTick = tick;
            while (_remoteDirections is { Count: > 0 } && _remoteDirections.Keys[0] < tick - HistoryLimit)
                _remoteDirections.RemoveAt(0);
            LastInputRejection = null;
            if (HasInputBarrier && !TryContinuePausedHold(ref input))
            {
                Suspend();
                return true;
            }
            var world = _published;
            if (world == null) return true;
            UsageTrace?.Record(input.Count == 0 ? "EmptyStep" : "InputStep", tick);
            var stepEpoch = _predictionEpoch;
            _steppingPublishedWorld = true;
            try
            {
                var stepped = TryStep(world, input, out var rejection);
                if (!IsCurrentStep()) return true;
                if (stepped)
                {
                    var observation = world.Read();
                    if (!IsCurrentStep()) return true;
                    _observation = observation;
                    _hasPublishedRemoteDirection = _hasPublishedRemoteDirection && TryResolveRemoteDirection(tick, out _);
                    LastInputRejection = rejection;
                    UsageTrace?.TraceMoves(PublishedRevision, "Predicted", input, tick, TerminalThrough, rejection != null);
                    return true;
                }
                LastCandidateFailure = new InvalidOperationException($"已发布施法在 Tick {tick} 推进失败。");
            }
            catch (Exception failure)
            {
                if (!IsCurrentStep()) return true;
                LastCandidateFailure = failure;
            }
            finally { _steppingPublishedWorld = false; }
            Suspend();
            return true;

            bool IsCurrentStep() => !_disposed && ReferenceEquals(_published, world) && _predictionEpoch == stepEpoch;
        }

        /// <summary>
        /// 时钟等待或暂停时仍记录已发送输入的身份，复用原 pending 容量与终结规则。
        /// 不推进 C、不制造空历史；仅隔离实验保留连续同向输入，等待新基线重新验证。
        /// </summary>
        internal bool RecordAuthorityInputs(in LocalStateSyncCastScope scope, int sampledTick,
            IReadOnlyList<LocalStateSyncTickCommand> commands)
        {
            if (_disposed || _steppingPublishedWorld || !HasBaseline || !Scope.Matches(in scope) ||
                sampledTick <= AuthorityTick || commands == null || commands.Count == 0 ||
                commands.Count > PendingLimit - _pending.Count ||
                !LocalStateSyncTickInputs.TrySeal(in scope, sampledTick, commands, _lastInput, MovementEnabled, out var input)) return false;
            var held = _experimentPausedHolds && (long)sampledTick == (long)ClockTick + 1 &&
                input.Count == 1 && input[0].Move is { } move && (move.MoveX != 0 || move.MoveZ != 0) &&
                _pending.Count > 0 && _pending[^1].Tick < sampledTick && _pending[^1].Directions is { Count: 1 } previous &&
                previous[0].Move is { } prior && prior.MoveX == move.MoveX && prior.MoveZ == move.MoveZ;
            foreach (var command in input)
            {
                var reason = command.Barrier == LocalStateSyncInputBarrier.None
                    ? LocalStateSyncInputBarrier.PredictionPaused : command.Barrier;
                _pending.Add((sampledTick, command.Sequence, reason, held ? input : null));
                _lastInput = command.Sequence;
            }
            UsageTrace?.TraceMoves(_revision, "AuthorityOnly", input, sampledTick, TerminalThrough);
            Suspend();
            return true;
        }

        internal LocalStateSyncCastResult Adopt(in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor,
            LocalStateSyncCastTerminalProof? terminal, bool retainPredictionUntilReady = false,
            bool requireInputFreeReplay = false, bool withdrawPreviousOnFailure = false, bool allowPrediction = true,
            bool deferCandidate = false)
        {
            var stamp = anchor.Stamp;
            if (_disposed || !Scope.Matches(in stamp.Scope) || stamp.Revision <= _revision || stamp.Tick < AuthorityTick)
                return LocalStateSyncCastResult.Ignored;

            var firstCommit = _revision == 0;
            var previousWorld = _published;
            var defer = deferCandidate && !requireInputFreeReplay;
            var keepPrevious = !defer && retainPredictionUntilReady && previousWorld != null && stamp.Tick <= ClockTick &&
                !(_experimentPausedHolds && HasInputBarrier);
            _deferred = null;
            TrimCommittedReplayTicks(stamp.Tick);
            _revision = stamp.Revision;
            AuthorityTick = stamp.Tick;
            ClockTick = Math.Max(ClockTick, AuthorityTick);
            var targetTick = ClockTick;
            var expectedEpoch = keepPrevious ? _predictionEpoch : unchecked(_predictionEpoch + 1);
            _authority = anchor.Observation;
            LastCandidateFailure = null;
            LastRecoveryFailure = LocalStateSyncCastRecoveryFailure.None;
            PausedHoldDecision = null;
            PausedHoldSequence = 0;
            PausedHoldRevision = stamp.Revision;
            LastRecoveryTiming = null;
            LastRecoveryEvidence = null;
            LastRestoreTiming = null;
            LastInputRejection = null;
            LastReplay = Array.Empty<(int, long?, TObservation, string, IReadOnlyList<LocalStateSyncTickCommand>)>();
            var retired = keepPrevious || Suspend();
            if (_disposed || _predictionEpoch != expectedEpoch || _revision != stamp.Revision ||
                AuthorityTick != stamp.Tick || ClockTick != targetTick) return LocalStateSyncCastResult.Ignored;
            if (terminal is not { } proof || !stamp.Matches(in proof.Stamp) ||
                proof.Through < TerminalThrough || proof.Through < 0 || (!firstCommit && proof.Through > _lastInput) ||
                _pending.Exists(input => input.Sequence <= proof.Through && input.Tick > stamp.Tick))
                return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.TerminalProof);

            if (proof.Through > TerminalThrough) UsageTrace?.TraceTerminal(stamp.Revision, stamp.Tick, proof.Through);
            TerminalThrough = proof.Through;
            _lastInput = Math.Max(_lastInput, TerminalThrough);
            _pending.RemoveAll(input => input.Sequence <= TerminalThrough);
            if (!retired) return Reject(LocalStateSyncCastResult.CandidateFailed, LocalStateSyncCastRecoveryFailure.PreviousWorldRelease);
            if (HasInputBarrier)
            {
                if (!_experimentPausedHolds || !CanRecoverPausedHolds(in anchor))
                    return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.InputBarrier);
                PausedHoldDecision = "Admitted";
            }
            if (!allowPrediction)
                return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.PredictionPaused);
            if (defer)
            {
                _deferred = anchor;
                return LocalStateSyncCastResult.Deferred;
            }
            return RestoreCandidate(in anchor, previousWorld, keepPrevious, requireInputFreeReplay, withdrawPreviousOnFailure);

            LocalStateSyncCastResult Reject(LocalStateSyncCastResult result, LocalStateSyncCastRecoveryFailure reason)
            {
                LastRecoveryFailure = reason;
                if (withdrawPreviousOnFailure && keepPrevious) Suspend();
                return result;
            }
        }

        /// <summary>
        /// 仅消费一次已经提交并通过终结证明的最新截面，不重新提交基线或裁剪输入。
        /// 暂停、新提交和推进均撤销旧截面；调用方负责在构建前后重新检查时钟。
        /// </summary>
        internal LocalStateSyncCastResult RestoreDeferred(long revision)
        {
            if (_disposed || _deferred is not { } anchor || _revision != revision || anchor.Stamp.Revision != revision)
                return LocalStateSyncCastResult.Ignored;
            _deferred = null;
            return RestoreCandidate(in anchor, null, false, false, false);
        }

        private LocalStateSyncCastResult RestoreCandidate(in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor,
            ILocalStateSyncCastWorld<TAnchor, TObservation> previousWorld, bool keepPrevious,
            bool requireInputFreeReplay, bool withdrawPreviousOnFailure)
        {
            var stamp = anchor.Stamp;
            var expectedEpoch = _predictionEpoch;
            var targetTick = ClockTick;
            var replayTicks = targetTick - stamp.Tick;
            if (replayTicks > HistoryLimit)
                return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.HistoryWindow);
            if (requireInputFreeReplay && _pending.Count != 0)
                return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.InputFreeReplayRequired);
            for (var offset = 1; offset <= replayTicks; offset++)
                if (!_history.ContainsKey(stamp.Tick + offset))
                    return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.MissingReplayTick);
            if (!TryPlanOvertakenDirections(in anchor, targetTick, out var rebased))
                return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline);
            if (_experimentPausedHolds && HasInputBarrier)
            {
                foreach (var pending in _pending)
                {
                    if (pending.Barrier == LocalStateSyncInputBarrier.None || pending.Tick > targetTick) continue;
                    if (_history[pending.Tick].Count != 0 || rebased?.ContainsKey(pending.Tick) == true)
                    {
                        PausedHoldDecision = "HistoryConflict";
                        PausedHoldSequence = pending.Sequence;
                        return Reject(LocalStateSyncCastResult.AuthorityOnly, LocalStateSyncCastRecoveryFailure.InputBarrier);
                    }
                    rebased ??= new Dictionary<int, LocalStateSyncTickInputs>();
                    rebased.Add(pending.Tick, pending.Directions);
                }
            }

            ILocalStateSyncCastWorld<TAnchor, TObservation> candidate = null;
            var published = false;
            var phase = LocalStateSyncCastRecoveryFailure.CandidateCreation;
            try
            {
                var measure = MeasureRecovery;
                var restoreStart = measure ? Stopwatch.GetTimestamp() : 0;
                var created = _create();
                if (created == null || ReferenceEquals(created, previousWorld) || ReferenceEquals(created, _published))
                    throw new InvalidOperationException("预测候选工厂必须返回独立拥有的新世界。");
                candidate = created;
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                var createEnd = measure ? Stopwatch.GetTimestamp() : 0;
                phase = LocalStateSyncCastRecoveryFailure.CandidateRestore;
                if (candidate is ILocalStateSyncRestoreDiagnostics diagnostics) diagnostics.MeasureRestore = measure;
                candidate.Restore(anchor.State);
                var replayStart = measure ? Stopwatch.GetTimestamp() : 0;
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                var evidence = CaptureRecoveryEvidence ? ObserveImport(candidate, in anchor, targetTick, rebased == null) : null;
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                phase = LocalStateSyncCastRecoveryFailure.RemoteLifetime;
                if (_remoteDirections != null && (candidate is not ILocalStateSyncRemoteDirectionWorld remote ||
                    !remote.TryReadRemotePose(_remoteActorId, _remoteVersion, out _, out _)))
                    throw new InvalidOperationException("远端方向候选缺少已绑定的角色生命周期。");
                var steps = new (int Tick, long? Input, TObservation State, string Rejection, IReadOnlyList<LocalStateSyncTickCommand> Commands)[replayTicks];
                var remoteCovered = TryResolveRemoteDirection(stamp.Tick, out _);
                phase = LocalStateSyncCastRecoveryFailure.Replay;
                for (var offset = 0; offset < replayTicks; offset++)
                {
                    if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                    var tick = stamp.Tick + offset + 1;
                    var input = rebased != null && rebased.TryGetValue(tick, out var directions)
                        ? directions : _history[tick].After(TerminalThrough);
                    remoteCovered = remoteCovered && TryResolveRemoteDirection(tick, out _);
                    if (!TryStep(candidate, input, out var rejection))
                        throw new InvalidOperationException($"施法候选在 Tick {tick} 追平失败。");
                    if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                    steps[offset] = (tick, input.Count == 0 ? null : input[0].Sequence, candidate.Read(), rejection, input);
                }
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                if (requireInputFreeReplay)
                {
                    phase = LocalStateSyncCastRecoveryFailure.ReplayValidation;
                    if (candidate is not ILocalStateSyncPostReplayValidation validation)
                        throw new InvalidOperationException("候选没有声明空输入追平后的验证能力。");
                    validation.ValidateInputFreeReplay();
                }
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                phase = LocalStateSyncCastRecoveryFailure.Observation;
                var observation = candidate.Read();
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                var publishStart = measure ? Stopwatch.GetTimestamp() : 0;
                var previous = _published;
                var next = candidate;
            _published = next;
            PublishedRevision = stamp.Revision;
            UsageTrace?.Publish(stamp.Revision, targetTick);
            if (UsageTrace is { } trace)
                foreach (var step in steps)
                    trace.TraceMoves(stamp.Revision, "Replayed", step.Commands, step.Tick, TerminalThrough, step.Rejection != null);
                published = true;
                candidate = null;
                _observation = observation;
                _hasPublishedRemoteDirection = remoteCovered;
                LastReplay = steps;
                LastRecoveryEvidence = evidence;
                if (_experimentPausedHolds && HasInputBarrier) PausedHoldPublications++;
                var releaseStart = measure ? Stopwatch.GetTimestamp() : 0;
                if (measure && next is ILocalStateSyncRestoreDiagnostics restored) LastRestoreTiming = restored.RestoreTiming;
                if (measure) LastRecoveryTiming = (replayStart - restoreStart, publishStart - replayStart, replayTicks,
                    releaseStart - publishStart, createEnd - restoreStart, 0);
                var released = TryRelease(previous);
                /*
                 * 释放入口允许重入提交或暂停；旧尝试不能覆盖新发布的诊断。
                 * 普通推进并不替换本次发布，仍可补齐这次旧世界释放的成本。
                 */
                if (!_disposed && _predictionEpoch == expectedEpoch && _revision == stamp.Revision &&
                    ReferenceEquals(_published, next))
                {
                    if (!released) LastRecoveryFailure = LocalStateSyncCastRecoveryFailure.PublishedWorldRelease;
                    if (measure) LastRecoveryTiming = (replayStart - restoreStart, publishStart - replayStart, replayTicks,
                        releaseStart - publishStart, createEnd - restoreStart, Stopwatch.GetTimestamp() - releaseStart);
                }
                return !_disposed && _predictionEpoch == expectedEpoch && _revision == stamp.Revision &&
                    ReferenceEquals(_published, next)
                    ? LocalStateSyncCastResult.Published : LocalStateSyncCastResult.Ignored;
            }
            catch (Exception failure)
            {
                if (!IsCurrentAttempt()) return LocalStateSyncCastResult.Ignored;
                LastCandidateFailure = failure;
                LastRecoveryFailure = phase;
                return LocalStateSyncCastResult.CandidateFailed;
            }
            finally
            {
                if (!published) Fail(LocalStateSyncCastResult.CandidateFailed);
                TryRelease(candidate, recordFailure: IsCurrentAttempt());
            }

            bool IsCurrentAttempt() => !_disposed && _predictionEpoch == expectedEpoch && _revision == stamp.Revision &&
                AuthorityTick == stamp.Tick && ClockTick == targetTick;

            LocalStateSyncCastResult Reject(LocalStateSyncCastResult result, LocalStateSyncCastRecoveryFailure reason)
            {
                LastRecoveryFailure = reason;
                return Fail(result);
            }

            LocalStateSyncCastResult Fail(LocalStateSyncCastResult result)
            {
                if (withdrawPreviousOnFailure && keepPrevious && !_disposed && _predictionEpoch == expectedEpoch &&
                    _revision == stamp.Revision && ReferenceEquals(_published, previousWorld))
                    Suspend();
                return result;
            }
        }

        private RecoveryEvidence ObserveImport(ILocalStateSyncCastWorld<TAnchor, TObservation> candidate,
            in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor, int targetTick, bool ordinaryReplay)
        {
            var imported = default(TObservation);
            var observed = false;
            try { imported = candidate.Read(); observed = true; }
            catch (Exception) { }
            var stamp = anchor.Stamp;
            List<(int Tick, long Sequence)> expected = null;
            if (ordinaryReplay)
            {
                expected = new List<(int Tick, long Sequence)>(_pending.Count);
                foreach (var pending in _pending)
                {
                    if (pending.Tick <= stamp.Tick || pending.Barrier != LocalStateSyncInputBarrier.None)
                    {
                        expected = null;
                        break;
                    }
                    if (pending.Tick <= targetTick) expected.Add((pending.Tick, pending.Sequence));
                }
            }
            return new RecoveryEvidence(stamp.Revision, stamp.Tick, targetTick, TerminalThrough,
                anchor.Observation, imported, observed, expected);
        }

        /// <summary>
        /// 释放不再需要重演的 Tick；待终结输入仍只由同次提交的有效证明裁剪。
        /// </summary>
        private void TrimCommittedReplayTicks(int committedTick)
        {
            if (committedTick >= ClockTick)
            {
                _history.Clear();
                return;
            }

            var firstRetainedTick = Math.Max(AuthorityTick + 1, ClockTick - HistoryLimit + 1);
            for (var tick = firstRetainedTick; tick <= committedTick; tick++)
                _history.Remove(tick);
        }

        private bool CanRecoverPausedHolds(in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor)
        {
            if (!CanCompressHeldPair(in anchor, true, out var reason, out var sequence))
            {
                PausedHoldDecision = reason;
                PausedHoldSequence = sequence;
                return false;
            }
            var previous = 0;
            foreach (var pending in _pending)
            {
                string rejection = null;
                if (pending.Tick <= previous) rejection = "TickOrder";
                else if ((long)pending.Tick > (long)ClockTick + 1) rejection = "BeyondHead";
                else if (pending.Barrier != LocalStateSyncInputBarrier.None && pending.Barrier != LocalStateSyncInputBarrier.PredictionPaused)
                    rejection = "OtherBarrier";
                else if (pending.Barrier == LocalStateSyncInputBarrier.PredictionPaused && pending.Tick <= anchor.Stamp.Tick)
                    rejection = "OvertakenPause";
                if (rejection != null)
                {
                    PausedHoldDecision = rejection;
                    PausedHoldSequence = pending.Sequence;
                    return false;
                }
                previous = pending.Tick;
            }
            return true;
        }

        private bool TryContinuePausedHold(ref LocalStateSyncTickInputs input)
        {
            if (!_experimentPausedHolds || _published == null) return false;
            var last = _pending[^1];
            if (input.Count == 0)
            {
                if (last.Tick == input.Tick) input = last.Directions;
                return true;
            }
            return input.Count == 1 && input[0].Move is { } move && _pending.Count > 1 &&
                _pending[^2].Tick < input.Tick && _pending[^2].Directions is { Count: 1 } previous &&
                previous[0].Move is { } held && held.MoveX == move.MoveX && held.MoveZ == move.MoveZ;
        }

        private bool TryPlanOvertakenDirections(in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor, int target,
            out Dictionary<int, LocalStateSyncTickInputs> plan)
        {
            var baseline = anchor.Stamp.Tick;
            plan = null;
            if (_pending.Count == 0 || _pending[0].Tick > baseline) return true;
            var firstTick = _pending[0].Tick;
            if (!MovementEnabled || target - firstTick >= HistoryLimit) return false;

            if (_pending.Count >= 3 && _pending[1].Tick <= baseline && _pending[2].Tick > baseline &&
                _pending[2].Tick - baseline >= 3 && _pending[1].Tick - firstTick + 1 >= _pending[2].Tick - baseline &&
                _pending[1].Tick - firstTick + 1 <= target - baseline && CanCompressHeldPair(in anchor, false, out _, out _))
            {
                var firstExecution = baseline + 1;
                var secondExecution = _pending[2].Tick - 1;
                if (_history[firstExecution].Count != 0 || _history[secondExecution].Count != 0) return false;
                plan = new Dictionary<int, LocalStateSyncTickInputs>(2)
                {
                    [firstExecution] = _pending[0].Directions.ReplayDirectionsAt(firstExecution, TerminalThrough),
                    [secondExecution] = _pending[1].Directions.ReplayDirectionsAt(secondExecution, TerminalThrough)
                };
                return true;
            }

            var lastExecution = baseline;
            LocalStateSyncTickInputs previous = null;
            foreach (var pending in _pending)
            {
                if (pending.Tick > baseline) return pending.Tick > lastExecution;
                var batch = pending.Directions;
                if (batch == null) return false;
                if (ReferenceEquals(previous, batch)) continue;
                var offset = pending.Tick - firstTick + 1;
                if (offset > target - baseline) return false;
                lastExecution = baseline + offset;
                if (_history[lastExecution].Count != 0) return false;
                plan ??= new Dictionary<int, LocalStateSyncTickInputs>();
                plan.Add(lastExecution, batch.ReplayDirectionsAt(lastExecution, TerminalThrough));
                previous = batch;
            }
            return true;
        }

        private bool CanCompressHeldPair(in LocalStateSyncCastAnchor<TAnchor, TObservation> anchor, bool allowEmptyFlight,
            out string reason, out long sequence)
        {
            sequence = 0;
            reason = "MissingRoster";
            if (anchor.State is not LocalStateSyncBattleCastCut cut || cut.Roster == null) return false;
            reason = "CutTickMismatch";
            if (cut.Tick != anchor.Stamp.Tick) return false;
            reason = "Windup";
            if (cut.Windup != null) return false;
            if (cut.Projectile != null || cut.Roster.Flight != null)
            {
                reason = "ProjectileOrHit";
                if (cut.Projectile?.ActorId != null || cut.Projectile?.Hit != null) return false;
                reason = "EmptyProjectileCut";
                if (!allowEmptyFlight || !ReferenceEquals(cut.Projectile, cut.Roster.Flight) ||
                    !cut.Roster.MatchesEmptyFlight(in anchor.Stamp, ProjectileMask)) return false;
            }
            sequence = _pending[0].Sequence;
            reason = DirectionFailure(_pending[0].Barrier);
            if (_pending[0].Directions is not { Count: 1 } first || first[0].Move is not { } held) return false;
            if (!cut.Roster.CanCompressHeldDirection(in anchor.Stamp, held.MoveX, held.MoveZ))
            {
                reason = !cut.Roster.Matches(in anchor.Stamp) ? "RosterStamp" :
                    !cut.Roster.SupportsLocalMovementInput ? "MovementUnsupported" :
                    cut.Roster.ActiveRunnerCount != 0 ? "ActiveRunner" : "AuthorityDirection";
                return false;
            }
            foreach (var pending in _pending)
            {
                sequence = pending.Sequence;
                if (pending.Directions is not { Count: 1 } batch || batch[0].Move is not { } move)
                {
                    reason = DirectionFailure(pending.Barrier);
                    return false;
                }
                if (move.MoveX == held.MoveX && move.MoveZ == held.MoveZ) continue;
                reason = move.MoveX == 0 && move.MoveZ == 0 ? "Stop" : "DirectionChange";
                return false;
            }
            reason = null;
            sequence = 0;
            return true;

            static string DirectionFailure(LocalStateSyncInputBarrier barrier) => barrier switch
            {
                LocalStateSyncInputBarrier.PredictionPaused => "NotRetained",
                LocalStateSyncInputBarrier.None => "NotSingleMove",
                _ => "OtherBarrier"
            };
        }

        private bool TryStep(ILocalStateSyncCastWorld<TAnchor, TObservation> world,
            LocalStateSyncTickInputs inputs, out string rejection)
        {
            rejection = null;
            if (inputs.HasBarrier) return false;
            var tick = inputs.Tick;
            if (_remoteDirections != null)
            {
                TryResolveRemoteDirection(tick, out var remoteDirection);
                if (world is not ILocalStateSyncRemoteDirectionWorld remote ||
                    !remote.TrySetRemoteDirection(_remoteActorId, _remoteVersion, remoteDirection.X, remoteDirection.Z)) return false;
            }
            if (world is ILocalStateSyncBatchWorld batch) return batch.TryStepBatch(inputs, out rejection);
            if (inputs.Count > 1) return false;
            var input = inputs.Count == 0 ? default : inputs[0];
            return input.Move is { } direction
                ? world is ILocalStateSyncMovementWorld movement && movement.TryStepMovement(tick, in direction, out rejection)
                : world.TryStep(tick, input.Press, out rejection);
        }

        void ILocalStateSyncCastSession.Suspend() => Suspend();

        internal bool Suspend()
        {
            _deferred = null;
            _predictionEpoch = unchecked(_predictionEpoch + 1);
            var previous = _published;
            _published = null;
            UsageTrace?.Retire(ClockTick);
            PublishedRevision = 0;
            _hasPublishedRemoteDirection = false;
            _observation = _authority;
            LastInputRejection = null;
            LastReplay = Array.Empty<(int, long?, TObservation, string, IReadOnlyList<LocalStateSyncTickCommand>)>();
            return TryRelease(previous);
        }

        private bool TryRelease(ILocalStateSyncCastWorld<TAnchor, TObservation> candidate, bool recordFailure = true)
        {
            var releaseEpoch = _predictionEpoch;
            var releaseRevision = _revision;
            try { candidate?.Dispose(); }
            catch (Exception failure)
            {
                if (recordFailure && _predictionEpoch == releaseEpoch && _revision == releaseRevision)
                    LastCandidateFailure = LastCandidateFailure == null
                        ? failure
                        : new AggregateException(LastCandidateFailure, failure);
                return false;
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _history.Clear();
            _pending.Clear();
            _remoteDirections?.Clear();
            _authority = default;
            if (!Suspend())
                throw new InvalidOperationException("结束施法会话时释放已发布候选失败。", LastCandidateFailure);
        }
    }
}

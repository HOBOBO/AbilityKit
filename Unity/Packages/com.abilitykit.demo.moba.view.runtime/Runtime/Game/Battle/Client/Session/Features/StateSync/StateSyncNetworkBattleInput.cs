using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Requests;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Battle.Config;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 显式有限配方的网络 HUD 接线。绑定内暂存有限未编号手势，封存时才分配帧和序号。
    /// 未终结输入、屏障和重演历史全部归 CastSession；发送复用传输原序号分配器。
    /// </summary>
    internal sealed class StateSyncNetworkBattleInput
    {
        private readonly BattleContext _context;
        private readonly NetworkTransport _transport;
        private readonly LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> _session;
        private readonly BattleMoveInputState _move = new BattleMoveInputState();
        private readonly Func<bool> _current;
        private readonly Action<Exception> _failed;
        private readonly IDispatcher _dispatcher;
        private readonly string _battleId, _roomId;
        private readonly int _version;
        private readonly LocalStateSyncInputPolicy _policy;
        internal const int GestureLimit = 16;
        private readonly Queue<Gesture> _gestures = new Queue<Gesture>(GestureLimit);
        /// <summary>
        /// 单次未编号手势的冻结值；普通按键与瞄准释放保留各自既定输入阶段。
        /// </summary>
        private readonly struct Gesture
        {
            internal readonly BattleSkillAimSubmitInput Value;
            internal readonly bool Aimed;
            internal Gesture(BattleSkillAimSubmitInput value, bool aimed) { Value = value; Aimed = aimed; }
        }
        private float _moveX, _moveZ;
        private bool _hasMove, _retired, _submissionFailed;
        internal Func<Guid, long, int, long, Action> BeginMoveTrace;
        private long _moveCapturedAt;
        private long _lastPureStopSequence;
        private bool _freshDirection;
        private int _sampledGestures;
        private PlayerInputCommand[] _sampled;

        /// <summary>
        /// 最近一次原始输入拒绝及累计次数；不参与预测资格，也不保存被拒绝手势。
        /// </summary>
        internal string LastRejection { get; private set; }
        internal long RejectedCount { get; private set; }
        internal int StagedCount => _gestures.Count;

        internal StateSyncNetworkBattleInput(BattleContext context, NetworkTransport transport,
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            string battleId, string roomId, int version, int firstSlot, int secondSlot,
            Func<bool> current, IDispatcher dispatcher, Action<Exception> failed)
        {
            if (!context.Plan.UsesStateSyncAuthority || transport.Options.StateSyncInputGeneration != session.Scope.InputGeneration ||
                version is not (3 or 4) || session.MovementEnabled && version != 4 || string.IsNullOrWhiteSpace(battleId) ||
                string.IsNullOrWhiteSpace(roomId) || transport.Options.PrepareSubmitInput == null ||
                transport.Options.SerializeSubmitInput == null || transport.Options.DeserializeSubmitInputResponse == null)
                throw new InvalidOperationException("网络 HUD 需要已协商的状态同步配方和原 scoped 输入传输。");
            _context = context; _transport = transport; _session = session;
            _battleId = battleId; _roomId = roomId; _version = version;
            _policy = new LocalStateSyncInputPolicy(version, session.Scope.EntityVersion, session.MovementEnabled,
                firstSlot, secondSlot);
            _current = current ?? throw new ArgumentNullException(nameof(current));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _failed = failed ?? throw new ArgumentNullException(nameof(failed));
        }

        /// <summary>
        /// 每个渲染 Update 只调用一次。键盘、点击、瞄准提交按来源顺序冻结为纯值；
        /// 禁用期间显式拒绝新手势，已有未编号值仍归当前绑定。
        /// </summary>
        internal void Capture(bool canSubmit)
        {
            _freshDirection = false;
            if (!IsCurrent()) return;
            if (canSubmit && _session.MovementEnabled)
            {
                if (!BattleHudInputSource.TryReadMove(_context, out var dx, out var dz))
                    BattleKeyboardInputSource.ReadMove(out dx, out dz);
                if (Finite(dx) && Finite(dz))
                {
                    if (BeginMoveTrace != null) _moveCapturedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                    _moveX = dx; _moveZ = dz; _hasMove = true;
                    _freshDirection = Math.Abs(dx) > 0.0001f || Math.Abs(dz) > 0.0001f;
                }
                else Reject("InvalidMovement");
            }
            if (BattleKeyboardInputSource.TryReadSkillSlotDown(out var keyboard))
                Stage(new BattleSkillAimSubmitInput(keyboard, 0, 0, 0, 0, 0, 0), false, canSubmit);
            if (BattleHudInputSource.TryConsumeSkillClick(_context, out var slot))
                Stage(new BattleSkillAimSubmitInput(slot, 0, 0, 0, 0, 0, 0), false, canSubmit);
            if (BattleHudInputSource.TryConsumeSkillAimSubmit(_context, out var aim))
                Stage(aim, true, canSubmit);
        }

        private void Stage(BattleSkillAimSubmitInput aim, bool aimed, bool canSubmit)
        {
            if (!canSubmit) { Reject("InputUnavailable"); return; }
            if (_gestures.Count == GestureLimit) { Reject("InputBufferFull"); return; }
            if (aim.Slot <= 0 || !Finite(aim.AimPosX) || !Finite(aim.AimPosY) || !Finite(aim.AimPosZ) ||
                !Finite(aim.AimDirX) || !Finite(aim.AimDirY) || !Finite(aim.AimDirZ))
            { Reject("InvalidGesture"); return; }
            _gestures.Enqueue(new Gesture(aim, aimed));
        }

        private void Reject(string reason)
        {
            LastRejection = reason;
            RejectedCount++;
            AbilityKit.Core.Logging.Log.Warning("状态同步原始输入拒绝：" + reason);
        }

        private bool IsCurrent() => !_retired && !_submissionFailed && _current() &&
            _transport.Options.StateSyncInputGeneration == _session.Scope.InputGeneration;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>
        /// 退役只清理尚未封存的绑定私有值，不接管已发送输入的终结。
        /// </summary>
        internal void Retire()
        {
            _retired = true;
            _gestures.Clear();
            _sampled = null;
            _sampledGestures = 0;
            _hasMove = false;
            _moveX = _moveZ = 0;
            _move.Reset();
        }

        internal bool CanPlaceStartLast(long previousSequence) =>
            _freshDirection && _gestures.Count == 0 && _sampled == null && IsCurrent() &&
            _lastPureStopSequence > 0 && _lastPureStopSequence == previousSequence;

        internal IReadOnlyList<LocalStateSyncTickCommand> Read(int tick, long previousSequence)
        {
            if (!IsCurrent() || _sampled != null) throw new InvalidOperationException("输入绑定失效或上批尚未提交。");
            if (_session.RemainingInputCapacity < LocalStateSyncTickInputs.Limit)
                return Array.Empty<LocalStateSyncTickCommand>();
            return BuildBatch(tick, previousSequence);
        }

        private IReadOnlyList<LocalStateSyncTickCommand> BuildBatch(int tick, long previousSequence)
        {
            if (!IsCurrent() || _sampled != null) throw new InvalidOperationException("输入绑定失效或上批尚未提交。");
            var player = new PlayerId(_session.Scope.PlayerId.ToString());
            var commands = new List<PlayerInputCommand>(LocalStateSyncTickInputs.Limit);
            if (_hasMove && _session.MovementEnabled && _move.TryGetMoveToSubmit(tick, _moveX, _moveZ, out var dx, out var dz))
                commands.Add(BattleInputCommandFactory.CreateMove(tick, player, dx, dz));
            _sampledGestures = Math.Min(_gestures.Count, LocalStateSyncTickInputs.Limit - 1);
            foreach (var gesture in _gestures.Take(_sampledGestures))
            {
                var aim = gesture.Value;
                commands.Add(gesture.Aimed
                    ? BattleInputCommandFactory.CreateSkillAimRelease(tick, player, aim.Slot,
                        aim.AimPosX, aim.AimPosY, aim.AimPosZ, aim.AimDirX, aim.AimDirY, aim.AimDirZ)
                    : BattleInputCommandFactory.CreateSkillSlot(tick, player, aim.Slot));
            }
            var values = new LocalStateSyncTickCommand[commands.Count];
            _sampled = new PlayerInputCommand[commands.Count];
            for (var i = 0; i < values.Length; i++)
            {
                _sampled[i] = Normalize(commands[i], tick, checked(previousSequence + i + 1));
                values[i] = Predictable(_sampled[i], previousSequence + i + 1,
                    !_policy.AllowsBatch(commands.Count));
            }
            if (values.Length == 0) _sampled = null;
            return values;
        }

        internal void Send(LocalStateSyncTickInputs batch)
        {
            var sampled = _sampled;
            _sampled = null;
            if (!IsCurrent() || sampled == null || sampled.Length != batch.Count)
                throw new InvalidOperationException("封存批次与当前唯一采样不匹配。");
            for (var i = 0; i < _sampledGestures; i++) _gestures.Dequeue();
            _sampledGestures = 0;
            _lastPureStopSequence = sampled.Length == 1 && !batch.HasBarrier &&
                sampled[0].OpCode == MobaOpCodes.Input.Move && _moveX == 0 && _moveZ == 0 ? batch[0].Sequence : 0;
            Submit(sampled, batch);
        }

        /// <summary>
        /// GM、Release、Cancel 及其他普通提交仍走权威入口，并在原账本登记屏障。
        /// 暂停时不要求有候选；容量不足时返回明确拒绝，不偷偷发送无法追踪的序号。
        /// </summary>
        internal bool SubmitAuthority(PlayerInputCommand command, PlayerId player, WorldId world)
        {
            var scope = _session.Scope;
            if (!IsCurrent() || !_context.CanSubmitGameplayInput || !_session.HasBaseline || player.Value != scope.PlayerId.ToString() ||
                command.Player.Value != player.Value || world.Value != scope.WorldId.ToString() ||
                _session.ClockTick == int.MaxValue) return false;
            if (_sampled != null || _session.RemainingInputCapacity < _gestures.Count + (_hasMove ? 1 : 0) + 1)
            { Reject("InputCapacity"); return false; }
            try
            {
                var tick = _session.ClockTick + 1;
                /* 先处理旧手势；足够容量已整体预留，各批仍由原账本逐批提交。 */
                do
                {
                    var previous = _session.LastInputSequence;
                    var staged = BuildBatch(tick, previous);
                    if (staged.Count == 0) break;
                    if (!LocalStateSyncTickInputs.TrySeal(in scope, tick, staged, previous,
                            _session.MovementEnabled, out var flush) || !_session.RecordAuthorityInputs(in scope, tick, flush))
                        throw new InvalidOperationException("旧手势权威封存失败。");
                    Send(flush);
                    if (!IsCurrent()) return false;
                } while (_gestures.Count > 0);
                var sequence = checked(_session.LastInputSequence + 1);
                command = Normalize(command, tick, sequence);
                LocalStateSyncTickCommand[] commands = { new LocalStateSyncTickCommand(tick, sequence,
                    scope.EntityVersion, LocalStateSyncInputBarrier.UnsupportedCommand) };
                if (!LocalStateSyncTickInputs.TrySeal(in scope, tick, commands, _session.LastInputSequence,
                        _session.MovementEnabled, out var batch) || !_session.RecordAuthorityInputs(in scope, tick, batch)) return false;
                return Submit(new[] { command }, batch);
            }
            catch (Exception failure)
            {
                Fail(failure);
                return false;
            }
        }

        private void Fail(Exception failure)
        {
            if (!IsCurrent()) return;
            _submissionFailed = true;
            _failed(failure);
        }

        private PlayerInputCommand Normalize(PlayerInputCommand command, int tick, long sequence)
        {
            var payload = command.Payload == null ? Array.Empty<byte>() : (byte[])command.Payload.Clone();
            if (command.OpCode == MobaOpCodes.Input.SkillInput)
            {
                var skill = SkillInputCodec.Deserialize(payload);
                skill.InputSequence = sequence;
                skill.EntityVersion = _session.Scope.EntityVersion;
                skill.TargetFrame = tick;
                skill.PredictionKey = 0;
                skill.InterruptEpoch = _context.ActionInterruptEpoch;
                payload = SkillInputCodec.Serialize(in skill);
            }
            return new PlayerInputCommand(new FrameIndex(tick), command.Player, command.OpCode, payload);
        }

        private LocalStateSyncTickCommand Predictable(PlayerInputCommand command, long sequence, bool forceAuthority)
        {
            var tick = command.Frame.Value;
            var version = _session.Scope.EntityVersion;
            if (!forceAuthority && command.OpCode == MobaOpCodes.Input.Move && _policy.MovementEnabled)
            {
                MobaMoveCodec.Deserialize(command.Payload, out var x, out var z);
                return new LocalStateSyncTickCommand(tick, sequence, version, x, z);
            }
            if (!forceAuthority && command.OpCode == MobaOpCodes.Input.SkillInput)
            {
                var skill = SkillInputCodec.Deserialize(command.Payload);
                return _policy.ProjectPress(tick, sequence, in skill);
            }
            return _policy.AuthorityOnly(tick, sequence);
        }

        private bool Submit(PlayerInputCommand[] commands, LocalStateSyncTickInputs batch)
        {
            var scope = _session.Scope;
            var prepared = new SequencedInput[commands.Length];
            for (var i = 0; i < commands.Length; i++)
            {
                if (!IsCurrent()) return false;
                var request = new SubmitInputRequest(new WorldId(scope.WorldId.ToString()), commands[i]);
                if (_transport.PrepareScopedStateSyncInput(scope.InputGeneration, request) is not SequencedInput value ||
                    value.InputGeneration != scope.InputGeneration)
                    throw new InvalidOperationException("原传输未返回当前输入代际的命令。");
                if (value.CommandSequence != (ulong)batch[i].Sequence)
                {
                    Fail(new InputGapException(batch[i].Sequence, value.CommandSequence));
                    return false;
                }
                prepared[i] = value;
            }
            if (!IsCurrent()) return false;
            if (_version == 4 && !batch.HasBarrier)
            {
                var request = new MobaStateSyncInputBatchRequest {
                    SessionToken = _transport.Options.SessionToken, BattleId = _battleId, RoomId = _roomId,
                    WorldId = scope.WorldId, PlayerId = checked((uint)scope.PlayerId), InputGeneration = scope.InputGeneration,
                    ActorId = scope.ActorId, EntityVersion = scope.EntityVersion, RequestedTick = batch.Tick,
                    Commands = commands.Select((command, i) => new MobaStateSyncBatchCommand {
                        Sequence = batch[i].Sequence, InputOpCode = command.OpCode, Payload = command.Payload }).ToArray()
                };
                var payload = MobaStateSyncInputBatchCodec.Encode(in request);
                if (!IsCurrent()) return false;
                var finishTrace = commands.Length == 1 && commands[0].OpCode == MobaOpCodes.Input.Move
                    ? BeginMoveTrace?.Invoke(scope.InputGeneration, batch[0].Sequence, batch.Tick, _moveCapturedAt) : null;
                _ = SendAsync((uint)MobaStateSyncInputBatchCodec.OpCode, payload, true);
                finishTrace?.Invoke();
            }
            else
                foreach (var command in prepared)
                {
                    var payload = _transport.Options.SerializeSubmitInput(command);
                    if (!IsCurrent()) return false;
                    _ = SendAsync(_transport.Options.OpSubmitInput, payload.ToArray(), false);
                }
            return IsCurrent();
        }

        private async Task SendAsync(uint opCode, byte[] bytes, bool batch)
        {
            try
            {
                byte[] response;
                try
                {
                    response = await _transport.SendBattleRecoveryRequestAsync(opCode, bytes, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                }
                catch (TimeoutException timeout)
                {
                    throw new InputGapException(timeout);
                }
                if (batch)
                {
                    var value = MobaStateSyncInputBatchCodec.DecodeResponse(response);
                    if (!value.Admitted) throw Rejection(value.Status);
                }
                else
                {
                    var value = _transport.Options.DeserializeSubmitInputResponse(new ArraySegment<byte>(response));
                    if (!value.Accepted) throw Rejection(value.Status);
                    if (value.ShouldResync)
                        throw new InvalidOperationException("状态同步权威输入未入队或要求恢复：" + value.Status);
                }
            }
            catch (Exception failure)
            {
                _dispatcher.Post(() => Fail(failure));
            }
        }

        internal static Exception Rejection(string status) => status == "RejectedByInputBuffer"
            ? new InputGapException()
            : new InvalidOperationException("状态同步输入未入队：" + status);

        /// <summary>
        /// 服务端明确拒绝入队且本路由不重发，已封存序号无法再终结。
        /// </summary>
        internal sealed class InputGapException : InvalidOperationException
        {
            internal InputGapException(long expected, ulong actual)
                : base($"原传输序号与预测账本分歧，整批未发送，需更换输入代际。账本={expected}，传输={actual}。") { }

            internal InputGapException() : base("状态同步输入缓冲拒绝入队，需要更换输入代际。") { }

            internal InputGapException(TimeoutException timeout)
                : base("状态同步输入回执超时，原指令结果未知，需要更换输入代际。", timeout) { }
        }
    }
}

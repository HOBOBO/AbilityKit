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
    /// 显式有限配方的网络 HUD 接线。仅在采样到提交期间暂存一个批次，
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
        private readonly int _version, _firstSlot, _secondSlot;
        private PlayerInputCommand[] _sampled;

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
            _battleId = battleId; _roomId = roomId; _version = version; _firstSlot = firstSlot; _secondSlot = secondSlot;
            _current = current ?? throw new ArgumentNullException(nameof(current));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _failed = failed ?? throw new ArgumentNullException(nameof(failed));
        }

        internal IReadOnlyList<LocalStateSyncTickCommand> Read(int tick, long previousSequence)
        {
            if (!_current() || _sampled != null) throw new InvalidOperationException("输入绑定失效或上批尚未提交。");
            var player = new PlayerId(_session.Scope.PlayerId.ToString());
            var commands = new List<PlayerInputCommand>();
            if (_session.MovementEnabled)
            {
                if (!BattleHudInputSource.TryReadMove(_context, out var dx, out var dz))
                    BattleKeyboardInputSource.ReadMove(out dx, out dz);
                if (_move.TryGetMoveToSubmit(tick, dx, dz, out dx, out dz))
                    commands.Add(BattleInputCommandFactory.CreateMove(tick, player, dx, dz));
            }
            if (BattleKeyboardInputSource.TryReadSkillSlotDown(out var keyboard))
                commands.Add(BattleInputCommandFactory.CreateSkillSlot(tick, player, keyboard));
            if (BattleHudInputSource.TryConsumeSkillClick(_context, out var slot))
                commands.Add(BattleInputCommandFactory.CreateSkillSlot(tick, player, slot));
            if (BattleHudInputSource.TryConsumeSkillAimSubmit(_context, out var aim))
                commands.Add(BattleInputCommandFactory.CreateSkillAimRelease(tick, player, aim.Slot,
                    aim.AimPosX, aim.AimPosY, aim.AimPosZ, aim.AimDirX, aim.AimDirY, aim.AimDirZ));
            var values = new LocalStateSyncTickCommand[commands.Count];
            _sampled = new PlayerInputCommand[commands.Count];
            for (var i = 0; i < values.Length; i++)
            {
                _sampled[i] = Normalize(commands[i], tick, checked(previousSequence + i + 1));
                values[i] = Predictable(_sampled[i], previousSequence + i + 1,
                    _version == 3 && commands.Count > 1);
            }
            if (values.Length == 0) _sampled = null;
            return values;
        }

        internal void Send(LocalStateSyncTickInputs batch)
        {
            var sampled = _sampled;
            _sampled = null;
            if (!_current() || sampled == null || sampled.Length != batch.Count)
                throw new InvalidOperationException("封存批次与当前唯一采样不匹配。");
            Submit(sampled, batch);
        }

        /// <summary>
        /// GM、Release、Cancel 及其他普通提交仍走权威入口，并在原账本登记屏障。
        /// 暂停时不要求有候选；容量不足时返回明确拒绝，不偷偷发送无法追踪的序号。
        /// </summary>
        internal bool SubmitAuthority(PlayerInputCommand command, PlayerId player, WorldId world)
        {
            var scope = _session.Scope;
            if (!_current() || !_context.CanSubmitGameplayInput || !_session.HasBaseline || player.Value != scope.PlayerId.ToString() ||
                command.Player.Value != player.Value || world.Value != scope.WorldId.ToString() ||
                _session.ClockTick == int.MaxValue) return false;
            var tick = _session.ClockTick + 1;
            var sequence = checked(_session.LastInputSequence + 1);
            command = Normalize(command, tick, sequence);
            LocalStateSyncTickCommand[] commands = { new LocalStateSyncTickCommand(tick, sequence,
                scope.EntityVersion, LocalStateSyncInputBarrier.UnsupportedCommand) };
            if (!LocalStateSyncTickInputs.TrySeal(in scope, tick, commands, _session.LastInputSequence,
                    _session.MovementEnabled, out var batch) || !_session.RecordAuthorityInputs(in scope, tick, batch)) return false;
            try
            {
                return Submit(new[] { command }, batch);
            }
            catch (Exception failure)
            {
                if (_current()) _failed(failure);
                return false;
            }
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
            if (!forceAuthority && command.OpCode == MobaOpCodes.Input.Move && _session.MovementEnabled)
            {
                MobaMoveCodec.Deserialize(command.Payload, out var x, out var z);
                return new LocalStateSyncTickCommand(tick, sequence, version, x, z);
            }
            if (!forceAuthority && command.OpCode == MobaOpCodes.Input.SkillInput)
            {
                var skill = SkillInputCodec.Deserialize(command.Payload);
                if (skill.Phase == SkillInputPhase.Press && skill.OpCode == 0 && skill.Payload == null &&
                    (skill.Slot == _firstSlot || skill.Slot == _secondSlot)) return new LocalStateSyncTickCommand(in skill);
            }
            return new LocalStateSyncTickCommand(tick, sequence, version, LocalStateSyncInputBarrier.UnsupportedCommand);
        }

        private bool Submit(PlayerInputCommand[] commands, LocalStateSyncTickInputs batch)
        {
            var scope = _session.Scope;
            var prepared = new SequencedInput[commands.Length];
            for (var i = 0; i < commands.Length; i++)
            {
                if (!_current()) return false;
                var request = new SubmitInputRequest(new WorldId(scope.WorldId.ToString()), commands[i]);
                if (_transport.Options.PrepareSubmitInput(request) is not SequencedInput value ||
                    value.InputGeneration != scope.InputGeneration || value.CommandSequence != (ulong)batch[i].Sequence)
                    throw new InvalidOperationException("原传输序号与预测账本分歧，不能继续预测。");
                prepared[i] = value;
            }
            if (!_current()) return false;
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
                if (!_current()) return false;
                _ = SendAsync((uint)MobaStateSyncInputBatchCodec.OpCode, payload, true);
            }
            else
                foreach (var command in prepared)
                {
                    var payload = _transport.Options.SerializeSubmitInput(command);
                    if (!_current()) return false;
                    _ = SendAsync(_transport.Options.OpSubmitInput, payload.ToArray(), false);
                }
            return true;
        }

        private async Task SendAsync(uint opCode, byte[] bytes, bool batch)
        {
            try
            {
                var response = await _transport.SendBattleRecoveryRequestAsync(opCode, bytes, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                if (batch)
                {
                    var value = MobaStateSyncInputBatchCodec.DecodeResponse(response);
                    if (!value.Admitted) throw new InvalidOperationException("状态同步批次未入队：" + value.Status);
                }
                else
                {
                    var value = _transport.Options.DeserializeSubmitInputResponse(new ArraySegment<byte>(response));
                    if (!value.Accepted || value.ShouldResync)
                        throw new InvalidOperationException("状态同步权威输入未入队或要求恢复：" + value.Status);
                }
            }
            catch (Exception failure)
            {
                _dispatcher.Post(() => { if (_current()) _failed(failure); });
            }
        }
    }
}

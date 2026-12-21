using System;
using System.Collections;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 原输入账本内的不可重演原因；不携带或执行未经准入的玩法载荷。
    /// </summary>
    internal enum LocalStateSyncInputBarrier { None, UnsupportedCommand, PredictionPaused }

    /// <summary>
    /// 仅将当前网络绑定已协商且可恢复的输入投影为预测命令。未覆盖的输入保留顺序屏障，
    /// 原始命令由宿主照常发送；增加预测能力不能绕过批次封存、权威终态和候选恢复检查。
    /// </summary>
    internal sealed class LocalStateSyncInputPolicy
    {
        private readonly int _version;
        private readonly int _entityVersion;
        private readonly int[] _pressSlots;
        internal bool MovementEnabled { get; }

        internal LocalStateSyncInputPolicy(int version, int entityVersion, bool movementEnabled, params int[] pressSlots)
        {
            if (version is not (3 or 4) || movementEnabled && version != 4 || entityVersion <= 0)
                throw new ArgumentException("预测输入需要有效的实体代际和已协商的恢复版本。");
            _version = version;
            _entityVersion = entityVersion;
            MovementEnabled = movementEnabled;
            _pressSlots = (int[])(pressSlots ?? throw new ArgumentNullException(nameof(pressSlots))).Clone();
            for (var index = 0; index < _pressSlots.Length; index++)
                if (_pressSlots[index] <= 0 || Array.IndexOf(_pressSlots, _pressSlots[index]) != index)
                    throw new ArgumentException("预测槽位必须为互不重复的正数。", nameof(pressSlots));
        }

        internal bool AllowsBatch(int count) => count > 0 && count <= LocalStateSyncTickInputs.Limit &&
            (_version == 4 || count == 1);

        internal static bool IsPlainPress(in SkillInputEvent skill) => skill.Phase == SkillInputPhase.Press &&
            skill.Slot > 0 && skill.OpCode == 0 && skill.Payload == null;

        internal LocalStateSyncTickCommand ProjectPress(int tick, long sequence, in SkillInputEvent skill)
        {
            if (skill.TargetFrame == tick && skill.InputSequence == sequence && skill.EntityVersion == _entityVersion &&
                IsPlainPress(in skill) && Array.IndexOf(_pressSlots, skill.Slot) >= 0)
                return new LocalStateSyncTickCommand(in skill);
            return AuthorityOnly(tick, sequence);
        }

        internal LocalStateSyncTickCommand AuthorityOnly(int tick, long sequence) =>
            new LocalStateSyncTickCommand(tick, sequence, _entityVersion, LocalStateSyncInputBarrier.UnsupportedCommand);
    }

    /// <summary>
    /// 原输入身份和目标 Tick；只支持已有方向移动和无附载 Press。
    /// </summary>
    internal readonly struct LocalStateSyncTickCommand
    {
        internal readonly int Tick, EntityVersion;
        internal readonly long Sequence;
        internal readonly SkillInputEvent? Press;
        internal readonly MobaActorIntent? Move;
        internal readonly bool HasFiniteDirection;
        internal readonly LocalStateSyncInputBarrier Barrier;

        internal LocalStateSyncTickCommand(in SkillInputEvent press) : this(in press, press.EntityVersion) { }

        internal LocalStateSyncTickCommand(in SkillInputEvent press, int entityVersion)
        {
            Tick = press.TargetFrame;
            EntityVersion = entityVersion;
            Sequence = press.InputSequence;
            Press = press;
            Move = null;
            HasFiniteDirection = false;
            Barrier = LocalStateSyncInputBarrier.None;
        }

        internal LocalStateSyncTickCommand(int tick, long sequence, int entityVersion, float dx, float dz)
        {
            Tick = tick;
            EntityVersion = entityVersion;
            Sequence = sequence;
            Move = MobaActorIntent.MoveDirection(dx, dz);
            Press = null;
            HasFiniteDirection = Math.Abs(dx) <= 1f && Math.Abs(dz) <= 1f;
            Barrier = LocalStateSyncInputBarrier.None;
        }

        internal LocalStateSyncTickCommand(int tick, long sequence, int entityVersion, LocalStateSyncInputBarrier barrier)
        {
            Tick = tick;
            Sequence = sequence;
            EntityVersion = entityVersion;
            Barrier = barrier;
            Press = null;
            Move = null;
            HasFiniteDirection = false;
        }
    }

    /// <summary>
    /// 同一生命周期内封存的有序输入。复制调用方容器，且不暴露可修改的数组；
    /// 结构校验全部通过后才交给会话消费序号，首次预测和重演使用同一份值。
    /// </summary>
    internal sealed class LocalStateSyncTickInputs : IReadOnlyList<LocalStateSyncTickCommand>
    {
        internal const int Limit = 8;
        private readonly LocalStateSyncTickCommand[] _commands;
        internal LocalStateSyncCastScope Scope { get; }
        internal int Tick { get; }
        /// <summary>
        /// 当前 Tick 已封存的命令数量，最多八条。
        /// </summary>
        public int Count => _commands.Length;
        /// <summary>
        /// 返回命令值的副本，保持封存时的数组次序。
        /// </summary>
        public LocalStateSyncTickCommand this[int index] => _commands[index];
        internal bool HasBarrier
        {
            get
            {
                foreach (var command in _commands)
                    if (command.Barrier != LocalStateSyncInputBarrier.None) return true;
                return false;
            }
        }

        private LocalStateSyncTickInputs(in LocalStateSyncCastScope scope, int tick, LocalStateSyncTickCommand[] commands)
        {
            Scope = scope;
            Tick = tick;
            _commands = commands;
        }

        internal static bool TrySeal(in LocalStateSyncCastScope scope, int tick,
            IReadOnlyList<LocalStateSyncTickCommand> commands, long previousSequence, bool movementEnabled,
            out LocalStateSyncTickInputs batch)
        {
            batch = null;
            if (commands == null || commands.Count > Limit || tick < 0) return false;
            var copy = new LocalStateSyncTickCommand[commands.Count];
            for (var index = 0; index < copy.Length; index++)
            {
                var command = commands[index];
                if (command.Tick != tick || command.EntityVersion != scope.EntityVersion ||
                    previousSequence == long.MaxValue || command.Sequence <= 0 || command.Sequence != previousSequence + 1)
                    return false;
                if (command.Barrier != LocalStateSyncInputBarrier.None)
                {
                    if (command.Barrier is not (LocalStateSyncInputBarrier.UnsupportedCommand or LocalStateSyncInputBarrier.PredictionPaused) ||
                        command.Press.HasValue || command.Move.HasValue) return false;
                }
                else if (command.Press is { } press)
                {
                    if (command.Move.HasValue || !LocalStateSyncInputPolicy.IsPlainPress(in press) ||
                        press.EntityVersion != 0 && press.EntityVersion != scope.EntityVersion) return false;
                }
                else if (command.Move is not { } move || !movementEnabled || !command.HasFiniteDirection || !move.IsValid()) return false;
                copy[index] = command;
                previousSequence = command.Sequence;
            }
            batch = new LocalStateSyncTickInputs(in scope, tick, copy);
            return true;
        }

        internal LocalStateSyncTickInputs After(long terminalThrough)
        {
            var first = 0;
            while (first < Count && _commands[first].Sequence <= terminalThrough) first++;
            if (first == 0) return this;
            var remaining = new LocalStateSyncTickCommand[Count - first];
            Array.Copy(_commands, first, remaining, 0, remaining.Length);
            var scope = Scope;
            return new LocalStateSyncTickInputs(in scope, Tick, remaining);
        }

        internal bool IsDirectionOnly
        {
            get
            {
                foreach (var command in _commands)
                    if (!command.Move.HasValue) return false;
                return Count != 0;
            }
        }

        internal LocalStateSyncTickInputs ReplayDirectionsAt(int executionTick, long terminalThrough)
        {
            if (executionTick <= Tick || !IsDirectionOnly)
                throw new InvalidOperationException("只能向后重排纯方向移动批次。");
            var scope = Scope;
            return new LocalStateSyncTickInputs(in scope, executionTick, After(terminalThrough)._commands);
        }

        /// <summary>
        /// 按输入序号遍历已封存命令，不暴露底层数组。
        /// </summary>
        public IEnumerator<LocalStateSyncTickCommand> GetEnumerator() => ((IEnumerable<LocalStateSyncTickCommand>)_commands).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// 将整个封存批次按序分发后只推进一次世界；不采集设备，也不发送输入。
    /// </summary>
    internal interface ILocalStateSyncBatchWorld
    {
        bool TryStepBatch(LocalStateSyncTickInputs batch, out string rejection);
    }
}

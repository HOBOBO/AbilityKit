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
                    if (command.Move.HasValue || press.Phase != SkillInputPhase.Press || press.Slot <= 0 ||
                        press.OpCode != 0 || press.Payload != null ||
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

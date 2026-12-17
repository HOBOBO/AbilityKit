#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 汇总候选转换的机器、来源、目标、触发键及来源状态停留时长，供条件和动作使用。
    /// </summary>
    public readonly struct TransitionContext
    {
        internal TransitionContext(
            TickContext tick,
            string machineId,
            string fromStateId,
            TransitionDefinition transition,
            string triggerId,
            long activeSinceRaw)
        {
            Tick = tick;
            MachineId = machineId;
            FromStateId = fromStateId;
            ToStateId = transition.ToStateId;
            TransitionId = transition.Id;
            TriggerId = triggerId;
            ActiveDurationRaw = checked(tick.TimeRaw - activeSinceRaw);
        }

        /// <summary>
        /// 返回本次候选求值或转换执行的逻辑帧及时间上下文。
        /// </summary>
        public TickContext Tick { get; }

        /// <summary>
        /// 返回候选转换归属的机器标识。
        /// </summary>
        public string MachineId { get; }

        /// <summary>
        /// 返回来源活动状态的标识。
        /// </summary>
        public string FromStateId { get; }

        /// <summary>
        /// 返回转换的目标状态标识；退出本机的转换没有目标。
        /// </summary>
        public string ToStateId { get; }

        /// <summary>
        /// 返回被求值或执行的转换标识。
        /// </summary>
        public string TransitionId { get; }

        /// <summary>
        /// 返回触发此转换的键；由帧驱动时为空字符串。
        /// </summary>
        public string TriggerId { get; }

        /// <summary>
        /// 返回当前固定时间减去来源状态起点的差，以 Q32.32 原始值表示。
        /// </summary>
        public long ActiveDurationRaw { get; }

        /// <summary>
        /// 返回来源状态已保持活动的定点时长。
        /// </summary>
        public Fixed64 ActiveDuration => Fixed64.FromRaw(ActiveDurationRaw);
    }
}

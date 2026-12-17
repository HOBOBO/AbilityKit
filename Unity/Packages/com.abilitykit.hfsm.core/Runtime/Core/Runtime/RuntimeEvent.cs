#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 标识运行时通知的生命周期事件种类。
    /// </summary>
    public enum RuntimeEventType
    {
        /// <summary>
        /// 根机器已完成初始化进入。
        /// </summary>
        Initialized = 0,
        /// <summary>
        /// 某个状态完成进入阶段的行为及进入动作。
        /// </summary>
        StateEntered = 1,
        /// <summary>
        /// 转换挂起时已向来源状态发出退出请求。
        /// </summary>
        ExitRequested = 2,
        /// <summary>
        /// 某个状态完成退出阶段的行为及退出动作。
        /// </summary>
        StateExited = 3,
        /// <summary>
        /// 某个转换完成自身的切换或嵌套机器退出路径。
        /// </summary>
        TransitionCompleted = 4,
        /// <summary>
        /// 根机器已退出，运行时不再处于初始化状态。
        /// </summary>
        Shutdown = 5,
        /// <summary>
        /// 运行时因执行或恢复异常进入故障状态。
        /// </summary>
        Faulted = 6,
        /// <summary>
        /// 结构及参与者载荷已成功恢复，不代表状态重新进入。
        /// </summary>
        Restored = 7,
    }

    /// <summary>
    /// 保存一条运行时通知的类别、逻辑时钟和关联标识。
    /// </summary>
    public readonly struct RuntimeEvent
    {
        internal RuntimeEvent(
            RuntimeEventType type,
            TickContext tick,
            string machineId,
            string stateId,
            string transitionId,
            string triggerId)
        {
            Type = type;
            Tick = tick;
            MachineId = machineId;
            StateId = stateId;
            TransitionId = transitionId;
            TriggerId = triggerId;
        }

        /// <summary>
        /// 返回该通知所属的事件类别。
        /// </summary>
        public RuntimeEventType Type { get; }

        /// <summary>
        /// 返回事件发生时的帧、时间及该次执行的时间增量。
        /// </summary>
        public TickContext Tick { get; }

        /// <summary>
        /// 返回事件关联的机器标识。
        /// </summary>
        public string MachineId { get; }

        /// <summary>
        /// 返回事件关联的状态标识；无关联状态时为空字符串。
        /// </summary>
        public string StateId { get; }

        /// <summary>
        /// 返回事件关联的转换标识；无关联转换时为空字符串。
        /// </summary>
        public string TransitionId { get; }

        /// <summary>
        /// 返回事件关联的触发键；未使用显式触发时为空字符串。
        /// </summary>
        public string TriggerId { get; }
    }
}

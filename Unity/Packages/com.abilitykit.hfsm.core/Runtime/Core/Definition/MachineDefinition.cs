#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 描述一台机器的初始状态、局部状态集合和转换集合。
    /// </summary>
    public sealed class MachineDefinition
    {
        /// <summary>
        /// 标识定义中的机器，供根入口、父状态和快照引用。
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// 不使用记忆状态时进入的初始状态标识，需引用本机器的状态。
        /// </summary>
        public string InitialStateId { get; set; } = string.Empty;

        /// <summary>
        /// 控制再次进入嵌套机器时是否优先选用已记住的状态。
        /// </summary>
        public bool RememberLastState { get; set; }

        /// <summary>
        /// 定义属于该机器的状态列表，状态标识在本机内唯一。
        /// </summary>
        public List<StateDefinition> States { get; set; } = new List<StateDefinition>();

        /// <summary>
        /// 定义本机的候选转换，求值顺序不采用此列表的原始顺序。
        /// </summary>
        public List<TransitionDefinition> Transitions { get; set; } = new List<TransitionDefinition>();
    }
}

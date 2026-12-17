#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 指定并行行为状态如何汇总各子行为的退出许可。
    /// </summary>
    public enum ParallelExitPolicy
    {
        /// <summary>
        /// 任一子行为允许退出即通过并行状态的退出检查。
        /// </summary>
        Any = 0,
        /// <summary>
        /// 所有子行为都允许退出才通过并行状态的退出检查。
        /// </summary>
        All = 1,
    }

    /// <summary>
    /// 描述机器中的一个状态，以及进入、退出与嵌套行为绑定。
    /// </summary>
    public sealed class StateDefinition
    {
        /// <summary>
        /// 标识该状态，供同一机器内的初始状态和转换引用。
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// 状态行为的绑定键；空键选择内置的无操作行为。
        /// </summary>
        public string BehaviorKey { get; set; } = string.Empty;

        /// <summary>
        /// 按列表顺序在状态进入时调用的逻辑动作绑定键。
        /// </summary>
        public List<string> LogicEntryActionKeys { get; set; } = new List<string>();

        /// <summary>
        /// 按列表顺序在状态退出时调用的逻辑动作绑定键。
        /// </summary>
        public List<string> LogicExitActionKeys { get; set; } = new List<string>();

        /// <summary>
        /// 可选的嵌套机器标识；同一嵌套机器最多由一个父状态持有。
        /// </summary>
        public string ChildMachineId { get; set; } = string.Empty;

        /// <summary>
        /// 非强制转换需要获得行为的退出许可；未立即获准时会挂起转换。
        /// </summary>
        public bool RequiresExitApproval { get; set; }

        /// <summary>
        /// 进入后立即检查该状态的局部无触发转换，而不等待下一次帧推进。
        /// </summary>
        public bool IsGhostState { get; set; }

        /// <summary>
        /// 按顺序构建和推进的独立并行行为绑定键；设置后不能同时配普通行为或嵌套机器。
        /// </summary>
        public List<string> ParallelBehaviorKeys { get; set; } = new List<string>();

        /// <summary>
        /// 并行行为的退出许可汇总规则，默认任一子行为同意即可。
        /// </summary>
        public ParallelExitPolicy ParallelExitPolicy { get; set; } = ParallelExitPolicy.Any;
    }
}

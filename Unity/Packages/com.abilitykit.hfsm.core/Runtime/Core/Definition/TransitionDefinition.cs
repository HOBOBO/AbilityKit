#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 描述一个状态转换候选，包括来源、目标、触发和退出约束。
    /// </summary>
    public sealed class TransitionDefinition
    {
        /// <summary>
        /// 标识该转换，优先级相同时按此标识的序号顺序比较。
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// 允许从本机任意活动状态匹配转换；启用时不要求指定来源状态。
        /// </summary>
        public bool FromAnyState { get; set; }

        /// <summary>
        /// 局部转换的来源状态标识；未启用任意来源时必须引用本机状态。
        /// </summary>
        public string FromStateId { get; set; } = string.Empty;

        /// <summary>
        /// 普通转换的目标状态标识；退出本机的转换无目标。
        /// </summary>
        public string ToStateId { get; set; } = string.Empty;

        /// <summary>
        /// 触发键；空键表示由正常帧推进和进入幽灵状态后的局部检查求值，而非显式触发。
        /// </summary>
        public string TriggerId { get; set; } = string.Empty;

        /// <summary>
        /// 条件的运行时绑定键；空键表示不需要额外条件。
        /// </summary>
        public string ConditionKey { get; set; } = string.Empty;

        /// <summary>
        /// 可选的转换动作绑定键，对应转换前后钩子。
        /// </summary>
        public string ActionKey { get; set; } = string.Empty;

        /// <summary>
        /// 候选转换按优先级降序求值；同优先级按转换标识的序号顺序比较。
        /// </summary>
        public int Priority { get; set; }

        /// <summary>
        /// 允许绕过来源状态的退出许可，不跳过触发匹配和条件检查。
        /// </summary>
        public bool ForceImmediate { get; set; }

        /// <summary>
        /// 请求退出嵌套机器并批准父机器的挂起转换。
        /// 此转换不配置目标状态，根机器不得使用。
        /// </summary>
        public bool ExitMachine { get; set; }

        /// <summary>
        /// 来源状态必须已活动的最短时长，以非负的 Q32.32 原始值表示。
        /// </summary>
        public long MinimumActiveDurationRaw { get; set; }

    }
}

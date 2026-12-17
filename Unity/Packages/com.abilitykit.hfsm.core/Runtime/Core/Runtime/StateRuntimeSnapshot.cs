#nullable enable
using System.Collections.Generic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 保存一个参与快照的状态的私有载荷，不代表该状态处于活动状态。
    /// </summary>
    public sealed class StateRuntimeSnapshot
    {
        /// <summary>
        /// 标识此状态所属的机器。
        /// </summary>
        public string MachineId { get; set; } = string.Empty;

        /// <summary>
        /// 标识该机器内的状态。
        /// </summary>
        public string StateId { get; set; } = string.Empty;

        /// <summary>
        /// 参与者定义的载荷版本，用于恢复前校验。
        /// </summary>
        public int PayloadVersion { get; set; }

        /// <summary>
        /// 由参与者解释的快照文本，运行时不解释业务字段。
        /// </summary>
        public string Payload { get; set; } = string.Empty;
    }
}

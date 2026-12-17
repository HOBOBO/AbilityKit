#nullable enable
using System.Collections.Generic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 保存单台机器的活动位置、记忆状态、挂起转换及活动起点。
    /// </summary>
    public sealed class MachineRuntimeSnapshot
    {
        /// <summary>
        /// 数据所属的机器标识，对应定义中的机器。
        /// </summary>
        public string MachineId { get; set; } = string.Empty;

        /// <summary>
        /// 当前活动状态标识；空字符串表示当前没有活动状态。
        /// </summary>
        public string ActiveStateId { get; set; } = string.Empty;

        /// <summary>
        /// 为后续重新进入保留的状态标识，未记忆时为空字符串。
        /// </summary>
        public string RememberedStateId { get; set; } = string.Empty;

        /// <summary>
        /// 等待退出许可的转换标识，无挂起转换时为空字符串。
        /// </summary>
        public string PendingTransitionId { get; set; } = string.Empty;

        /// <summary>
        /// 挂起转换的触发键；帧驱动的转换使用空字符串。
        /// </summary>
        public string PendingTriggerId { get; set; } = string.Empty;

        /// <summary>
        /// 当前活动状态起点的固定时间原始值，用于恢复停留时长。
        /// </summary>
        public long ActiveSinceRaw { get; set; }
    }
}

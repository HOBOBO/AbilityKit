#nullable enable
using System.Collections.Generic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{
    /// <summary>
    /// 保存运行时结构、时钟和状态私有载荷，不包含宿主、外部服务或观察器状态。
    /// </summary>
    public sealed class RuntimeSnapshot
    {
        /// <summary>
        /// 当前运行时接受的快照版本。
        /// </summary>
        public const int CurrentSnapshotVersion = 2;

        /// <summary>
        /// 快照的布局版本，创建时默认为当前版本。
        /// </summary>
        public int SnapshotVersion { get; set; } = CurrentSnapshotVersion;

        /// <summary>
        /// 捕获快照时使用的定义语义哈希，恢复时必须匹配。
        /// </summary>
        public long DefinitionHash { get; set; }

        /// <summary>
        /// 捕获时是否已经初始化。
        /// </summary>
        public bool Initialized { get; set; }

        /// <summary>
        /// 捕获时由运行时记录的逻辑帧。
        /// </summary>
        public int Frame { get; set; }

        /// <summary>
        /// 捕获时的固定时间，以 Q32.32 原始值保存。
        /// </summary>
        public long TimeRaw { get; set; }

        /// <summary>
        /// 各机器的结构快照，导出时按机器标识的序号顺序排列。
        /// </summary>
        public List<MachineRuntimeSnapshot> Machines { get; set; } =
            new List<MachineRuntimeSnapshot>();

        /// <summary>
        /// 各快照参与状态的私有载荷，导出时按机器及状态标识的序号顺序排列。
        /// </summary>
        public List<StateRuntimeSnapshot> States { get; set; } =
            new List<StateRuntimeSnapshot>();
    }
}

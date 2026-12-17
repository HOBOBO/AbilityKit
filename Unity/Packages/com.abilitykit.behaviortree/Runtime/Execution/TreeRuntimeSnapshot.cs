using System.Collections.Generic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 可用于同一运行定义的树状态快照，不包含树定义和宿主帧号、时间。
    /// 恢复会核对定义哈希和逐项对应的扁平节点标识。
    /// </summary>
    public sealed class TreeRuntimeSnapshot
    {
        /// <summary>
        /// 当前运行时生成的快照格式版本，独立于树定义格式版本。
        /// </summary>
        public const int CurrentSnapshotVersion = 1;

        /// <summary>
        /// 此快照采用的格式版本，恢复前按此版本选择迁移路径。
        /// </summary>
        public int SnapshotVersion { get; set; } = CurrentSnapshotVersion;
        /// <summary>
        /// 捕获时的运行定义哈希，恢复时须与目标实例匹配。
        /// </summary>
        public long DefinitionHash { get; set; }
        /// <summary>
        /// 捕获时树是否启用；恢复只接受代表已启用树的快照。
        /// </summary>
        public bool Enabled { get; set; }
        /// <summary>
        /// 捕获时树的整体执行状态。
        /// </summary>
        public NodeState TreeState { get; set; }
        /// <summary>
        /// 按拓扑扁平索引顺序排列的节点状态列表。
        /// </summary>
        public List<NodeRuntimeSnapshot> Nodes { get; set; } = new();
        /// <summary>
        /// 按捕获顺序保存的运行栈，包含主栈及当前并行分支栈。
        /// </summary>
        public List<RunStackSnapshot> RunStacks { get; set; } = new();
        /// <summary>
        /// 快照中的条件重评估记录，用于恢复条件的结果基线和中止范围。
        /// </summary>
        public List<ConditionalReevaluateSnapshot> ConditionalReevaluates { get; set; } = new();
        /// <summary>
        /// 捕获的黑板值；为空时恢复保留目标实例现有的黑板值。
        /// </summary>
        public BlackboardValueSnapshot? Blackboard { get; set; }
    }

}

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 保存已登记条件的重评估基线及其所属分支，用于重建中止记录。
    /// </summary>
    public sealed class ConditionalReevaluateSnapshot
    {
        /// <summary>
        /// 条件节点在已编译拓扑中的扁平索引。
        /// </summary>
        public int Index { get; set; }
        /// <summary>
        /// 用于和下一次求值结果比较的条件状态。
        /// </summary>
        public NodeState State { get; set; }
        /// <summary>
        /// 条件挂靠的组合节点的扁平索引；未挂靠时为 -1。
        /// </summary>
        public int CompositeIndex { get; set; }
        /// <summary>
        /// 条件所属分支在挂靠组合节点的直接子节点列表中的相对索引。
        /// </summary>
        public int BranchIndex { get; set; }
    }
}

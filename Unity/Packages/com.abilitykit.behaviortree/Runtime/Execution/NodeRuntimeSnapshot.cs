using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 保存单个节点在指定拓扑位置的执行状态、子节点游标及随机流状态。
    /// </summary>
    public sealed class NodeRuntimeSnapshot
    {
        /// <summary>
        /// 运行时节点标识，恢复时与同一拓扑位置的节点逐项匹配。
        /// </summary>
        public string NodeId { get; set; } = "";
        /// <summary>
        /// 捕获时节点的执行状态。
        /// </summary>
        public NodeState State { get; set; }
        /// <summary>
        /// 父节点的子节点推进游标，不保证指向实际子节点；叶节点为 -1。
        /// </summary>
        public int RunningChildIndex { get; set; } = -1;
        /// <summary>
        /// 由有状态节点自行捕获和解读的状态文本；为空时恢复不会调用节点的自定义状态恢复方法。
        /// </summary>
        public string? CustomState { get; set; }
        /// <summary>
        /// 节点随机流的第一个内部状态字。
        /// </summary>
        public ulong RandomS0 { get; set; }
        /// <summary>
        /// 节点随机流的第二个内部状态字。
        /// </summary>
        public ulong RandomS1 { get; set; }
        /// <summary>
        /// 节点随机流的序列计数，随内部状态字一并恢复。
        /// </summary>
        public ulong RandomSequence { get; set; }
    }
}

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 每次推进立即失败的叶节点，不修改执行上下文。
    /// </summary>
    public class FailNode : ActionNodeBase
    {
        /// <summary>
        /// 直接返回失败，不读取或写入黑板。
        /// </summary>
        public override NodeState OnTick(AbilityKit.BehaviorTree.Execution.ExecutionContext context) => NodeState.Failure;
    }
}

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 每次推进立即成功的叶节点，不修改执行上下文。
    /// </summary>
    public class SucceedNode : ActionNodeBase
    {
        /// <summary>
        /// 直接返回成功，不读取或写入黑板。
        /// </summary>
        public override NodeState OnTick(AbilityKit.BehaviorTree.Execution.ExecutionContext context) => NodeState.Success;
    }
}

using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 子节点成功后在后续推进中重试，直到收到失败并以失败结束。
    /// </summary>
    public class UntilFailureNode : DecoratorNode
    {
        /// <summary>
        /// 未收到失败结果时允许继续派发子节点。
        /// </summary>
        protected internal override bool CanExecute() => State != NodeState.Failure;

        /// <summary>
        /// 记录子节点退出时的结果，供后续派发判断使用。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
            => State = childState;
    }
}

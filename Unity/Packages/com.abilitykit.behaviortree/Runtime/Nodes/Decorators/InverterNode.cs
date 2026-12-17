using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 交换子节点的成功和失败结果，其他状态不变。
    /// </summary>
    public class InverterNode : DecoratorNode
    {
        /// <summary>
        /// 尚未激活或仍在运行时允许推进子节点。
        /// </summary>
        protected internal override bool CanExecute()
            => State is NodeState.Inactive or NodeState.Running;

        /// <summary>
        /// 记录子节点原始结果，结果转换在装饰阶段执行。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
            => State = childState;

        /// <summary>
        /// 成功映射为失败、失败映射为成功，其余状态原样返回。
        /// </summary>
        public override NodeState Decorate(NodeState state) => state switch
        {
            NodeState.Failure => NodeState.Success,
            NodeState.Success => NodeState.Failure,
            _ => state,
        };
    }
}

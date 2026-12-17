using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 按声明顺序尝试子节点；首次成功即完成，全部失败才失败。
    /// </summary>
    public class SelectorNode : CompositeNode
    {
        /// <summary>
        /// 将推进游标重置到首个候选子节点。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            RunningIndex = 0;
        }

        /// <summary>
        /// 候选未耗尽且当前未成功时允许继续派发。
        /// </summary>
        protected internal override bool CanExecute()
            => RunningIndex < ChildCount && State != NodeState.Success;

        /// <summary>
        /// 失败时推进到下一个候选，耗尽时失败；其他结果直接保留。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            State = childState == NodeState.Failure
                ? (++RunningIndex >= ChildCount ? NodeState.Failure : NodeState.Running)
                : childState;
        }

        /// <summary>
        /// 将推进位置回拨到触发中止的条件分支，并标记为运行中。
        /// </summary>
        protected internal override void OnConditionalAbort(int childIndex)
        {
            RunningIndex = childIndex;
            State = NodeState.Running;
        }
    }
}

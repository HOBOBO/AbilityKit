using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 按声明顺序执行子节点；遇到失败即停止，全部成功才成功。
    /// </summary>
    public class SequenceNode : CompositeNode
    {
        /// <summary>
        /// 将推进游标重置到首个子节点。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            RunningIndex = 0;
        }

        /// <summary>
        /// 子节点未耗尽且当前未失败时允许继续派发。
        /// </summary>
        protected internal override bool CanExecute()
            => RunningIndex < ChildCount && State != NodeState.Failure;

        /// <summary>
        /// 推进子节点游标；子节点成功时按剩余数量返回运行中或成功，否则保留子节点结果。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            RunningIndex++;
            State = childState == NodeState.Success
                ? (RunningIndex >= ChildCount ? NodeState.Success : NodeState.Running)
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

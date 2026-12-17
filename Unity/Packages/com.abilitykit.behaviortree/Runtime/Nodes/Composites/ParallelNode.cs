using System.Text;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 将子节点派发到独立的运行栈。默认在发现失败时返回失败，无失败且没有运行中的分支时返回成功。
    /// 任一成功模式按子节点声明顺序取首个能决定结果的成功或失败，因此同时存在两种结果时顺序会影响结论。
    /// </summary>
    public class ParallelNode : CompositeNode, NodeStateful
    {
        /// <summary>
        /// 成功策略的整型属性名；值为 1 时启用任一成功模式，其余值使用默认策略。
        /// </summary>
        public const string SuccessPolicyProperty = "successPolicy";

        private NodeState[] _childStates = System.Array.Empty<NodeState>();
        private bool _firstSuccess;

        /// <summary>
        /// 读取成功策略，并按直接子节点数量分配分支状态槽位。
        /// </summary>
        protected override void OnCompositeInit(in NodeInitContext context)
        {
            _firstSuccess = context.Properties.GetInt64(SuccessPolicyProperty, 0) == 1;
            _childStates = new NodeState[context.ChildCount];
        }

        /// <summary>
        /// 开始一轮执行时重置派发游标，并将各分支标为未激活。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            RunningIndex = 0;
            for (var i = 0; i < _childStates.Length; i++) _childStates[i] = NodeState.Inactive;
        }

        /// <summary>
        /// 将当前派发槽位标为运行中并推进游标，为下一个分支保留位置。
        /// </summary>
        protected internal override void OnChildStart()
        {
            _childStates[RunningIndex++] = NodeState.Running;
        }

        /// <summary>
        /// 按相对子节点索引记录已退出分支的结果。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            _childStates[childIndex] = childState;
        }

        /// <summary>
        /// 尚有未派发的直接子节点时允许创建新分支栈。
        /// </summary>
        protected internal override bool CanExecute() => RunningIndex < ChildCount;

        /// <summary>
        /// 条件中止后清空分支状态并从首项重新派发，不从指定分支索引继续。
        /// </summary>
        protected internal override void OnConditionalAbort(int childIndex)
        {
            RunningIndex = 0;
            for (var i = 0; i < _childStates.Length; i++) _childStates[i] = NodeState.Inactive;
        }

        /// <summary>
        /// 启用独立分支栈，由同一运行时推进，不表示并发线程执行。
        /// </summary>
        protected internal override bool CanRunParallel() => true;

        /// <summary>
        /// 按声明顺序汇总已记录的状态，不使用输入结果。
        /// 遇到失败立即返回失败；任一成功模式遇到成功也可立即返回；没有短路结果时，有运行中分支即返回运行中。
        /// </summary>
        protected internal override NodeState OverrideState(NodeState state)
        {
            var allComplete = true;
            for (var i = 0; i < _childStates.Length; i++)
            {
                if (_childStates[i] == NodeState.Running)
                {
                    allComplete = false;
                }
                else if (_childStates[i] == NodeState.Failure)
                {
                    return State = NodeState.Failure;
                }
                else if (_firstSuccess && _childStates[i] == NodeState.Success)
                {
                    return State = NodeState.Success;
                }
            }

            return State = allComplete ? NodeState.Success : NodeState.Running;
        }

        /// <summary>
        /// 按子节点声明顺序保存各分支状态的整数编码，以逗号分隔。
        /// </summary>
        public string CaptureState()
        {
            var builder = new StringBuilder();
            for (var i = 0; i < _childStates.Length; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append((int)_childStates[i]);
            }
            return builder.ToString();
        }

        /// <summary>
        /// 恢复各分支状态；空载荷将所有分支重置为未激活，非空载荷的项数须与子节点数量一致。
        /// </summary>
        public void RestoreState(string payload)
        {
            if (string.IsNullOrEmpty(payload))
            {
                for (var i = 0; i < _childStates.Length; i++) _childStates[i] = NodeState.Inactive;
                return;
            }

            var parts = payload.Split(',');
            if (parts.Length != _childStates.Length)
                throw new System.InvalidOperationException("BT parallel snapshot child count mismatch.");
            for (var i = 0; i < parts.Length; i++) _childStates[i] = (NodeState)int.Parse(parts[i]);
        }
    }
}

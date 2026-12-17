using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 在同一节点实例内仅允许子节点完成一次；后续进入直接返回配置结果，树重启不会清除标记。
    /// </summary>
    public class OnceNode : DecoratorNode, NodeStateful
    {
        /// <summary>
        /// 配置首次子节点完成后的固定结果；1 为成功，其他值为失败。
        /// </summary>
        public const string ResultAfterFirstProperty = "resultAfterFirst";

        private NodeState _result = NodeState.Failure;
        private bool _executed;

        /// <summary>
        /// 解析后续进入时直接返回的固定结果。
        /// </summary>
        protected override void OnInitParent(in NodeInitContext context)
        {
            _result = context.Properties.GetInt64(ResultAfterFirstProperty, 0) == 1
                ? NodeState.Success
                : NodeState.Failure;
        }

        /// <summary>
        /// 未激活或运行中时允许进入派发检查；是否实际执行子节点还取决于完成标记。
        /// </summary>
        protected internal override bool CanExecute()
            => State is NodeState.Inactive or NodeState.Running;

        /// <summary>
        /// 已记录一次子节点完成时，返回固定结果并跳过子节点；否则不提供覆盖结果。
        /// </summary>
        protected internal override bool TryTickOverride(AbilityKit.BehaviorTree.Execution.ExecutionContext context, out NodeState state)
        {
            if (_executed)
            {
                state = _result;
                return true;
            }

            state = default;
            return false;
        }

        /// <summary>
        /// 标记子节点已完成，并保留当次子节点的原始结果。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            _executed = true;
            State = childState;
        }

        /// <summary>
        /// 用 1 表示已完成过、0 表示尚未完成，随节点快照保存。
        /// </summary>
        public string CaptureState() => _executed ? "1" : "0";

        /// <summary>
        /// 仅当载荷为 1 时恢复为已完成，其他载荷均清除标记。
        /// </summary>
        public void RestoreState(string payload)
        {
            _executed = payload == "1";
        }
    }
}

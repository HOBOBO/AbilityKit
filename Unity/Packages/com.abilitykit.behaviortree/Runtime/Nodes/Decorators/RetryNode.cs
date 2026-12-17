using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 子节点成功时结束；失败后在配置预算内重试，预算耗尽时失败。
    /// </summary>
    public class RetryNode : DecoratorNode, NodeStateful
    {
        /// <summary>
        /// 配置首次执行之外的最大重试次数，默认 1；零不重试，负数不限次数。
        /// </summary>
        public const string CountProperty = "count";

        private long _count = 1;
        private long _attempts;

        /// <summary>
        /// 读取失败后的重试预算，缺失时允许重试一次。
        /// </summary>
        protected override void OnInitParent(in NodeInitContext context)
        {
            _count = context.Properties.GetInt64(CountProperty, 1);
        }

        /// <summary>
        /// 开始新一轮时清零已记录的失败次数。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            _attempts = 0;
        }

        /// <summary>
        /// 尚未激活或仍在运行时允许派发子节点；成功或耗尽预算后停止派发。
        /// </summary>
        protected internal override bool CanExecute()
            => State is NodeState.Inactive or NodeState.Running;

        /// <summary>
        /// 子节点成功时结束且不消耗预算；否则累计次数，超过已配置的非负预算时失败。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            if (childState == NodeState.Success)
            {
                State = NodeState.Success;
                return;
            }

            _attempts++;
            State = _count >= 0 && _attempts > _count ? NodeState.Failure : NodeState.Running;
        }

        /// <summary>
        /// 将本轮已记录的非成功次数保存为整数文本。
        /// </summary>
        public string CaptureState() => _attempts.ToString();

        /// <summary>
        /// 恢复本轮累计次数，不改变重试预算。
        /// </summary>
        public void RestoreState(string payload)
        {
            _attempts = long.Parse(payload);
        }
    }
}

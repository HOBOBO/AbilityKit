using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 按配置次数重复推进子节点；成功且未达次数时继续，完成最后一次成功后结束。
    /// 子节点非成功时记录其结果；派发条件本身只检查次数预算。
    /// </summary>
    public class RepeaterNode : DecoratorNode, NodeStateful
    {
        /// <summary>
        /// 配置子节点完成的次数上限，默认 1；负数表示不限次数，零不派发。
        /// </summary>
        public const string CountProperty = "count";

        private long _count = 1;
        private long _completed;

        /// <summary>
        /// 读取次数上限，缺失时默认执行一次。
        /// </summary>
        protected override void OnInitParent(in NodeInitContext context)
        {
            _count = context.Properties.GetInt64(CountProperty, 1);
        }

        /// <summary>
        /// 开始新一轮时清零已完成次数。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            _completed = 0;
        }

        /// <summary>
        /// 次数未耗尽或不限次数时允许再派发，不检查最近结果。
        /// </summary>
        protected internal override bool CanExecute()
            => _count < 0 || _completed < _count;

        /// <summary>
        /// 累计子节点完成次数；子节点成功时用剩余次数决定运行中或成功，非成功结果直接记入状态。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            _completed++;
            State = childState != NodeState.Success
                ? childState
                : (CanExecute() ? NodeState.Running : NodeState.Success);
        }

        /// <summary>
        /// 将本轮已完成的次数保存为整数文本。
        /// </summary>
        public string CaptureState() => _completed.ToString();

        /// <summary>
        /// 恢复本轮已完成次数；不改变配置的次数上限。
        /// </summary>
        public void RestoreState(string payload)
        {
            _completed = long.Parse(payload);
        }
    }
}

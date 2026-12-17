using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 使用宿主提供的定点时间限制子节点执行；达到截止时间时返回失败，可抢占仍在运行的子节点。
    /// </summary>
    public class TimeoutNode : DecoratorNode, NodeStateful
    {
        /// <summary>
        /// 配置执行时限，单位为定点秒，默认 1 秒。
        /// </summary>
        public const string DurationSecondsProperty = "durationSeconds";

        private Fixed64 _duration = Fixed64.One;
        private Fixed64 _deadline;

        /// <summary>
        /// 读取配置的执行时限，不额外限制正负值。
        /// </summary>
        protected override void OnInitParent(in NodeInitContext context)
        {
            _duration = context.Properties.GetFixed64(DurationSecondsProperty, Fixed64.One);
        }

        /// <summary>
        /// 未激活或运行中时允许派发检查；已到截止时间时可由门控拒绝执行。
        /// </summary>
        protected internal override bool CanExecute()
            => State is NodeState.Inactive or NodeState.Running;

        /// <summary>
        /// 保留已退出子节点的执行结果。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
            => State = childState;

        /// <summary>
        /// 以宿主当前时间加上配置时限作为本轮绝对截止时间。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            _deadline = context.Time + _duration;
        }

        /// <summary>
        /// 节点运行中且宿主时间达到或超过截止时间时，给出失败作为覆盖结果。
        /// </summary>
        protected internal override bool TryTickOverride(AbilityKit.BehaviorTree.Execution.ExecutionContext context, out NodeState state)
        {
            if (State == NodeState.Running && context.Time >= _deadline)
            {
                state = NodeState.Failure;
                return true;
            }

            state = default;
            return false;
        }

        /// <summary>
        /// 将绝对截止时间保存为定点数原始整数编码的文本。
        /// </summary>
        public string CaptureState() => _deadline.RawValue.ToString();

        /// <summary>
        /// 恢复绝对截止时间，不按当前时间重新计时。
        /// </summary>
        public void RestoreState(string payload)
        {
            _deadline = Fixed64.FromRaw(long.Parse(payload));
        }
    }
}

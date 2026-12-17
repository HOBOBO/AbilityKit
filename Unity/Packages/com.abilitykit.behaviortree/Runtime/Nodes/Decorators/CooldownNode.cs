using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 在冷却窗口内跳过子节点并返回配置结果。非门控停止会以宿主时间建立新的冷却窗口。
    /// </summary>
    public class CooldownNode : DecoratorNode, NodeStateful
    {
        /// <summary>
        /// 配置冷却时长，单位为定点秒，默认 1 秒。
        /// </summary>
        public const string CooldownSecondsProperty = "cooldownSeconds";
        /// <summary>
        /// 配置冷却期内跳过子节点时的结果；1 为成功，其他值为失败。
        /// </summary>
        public const string ResultOnCooldownProperty = "resultOnCooldown";

        private Fixed64 _cooldown = Fixed64.One;
        private NodeState _result = NodeState.Failure;
        private Fixed64 _readyAt;
        private bool _gateFired;

        /// <summary>
        /// 读取冷却时长与窗口内的固定结果。
        /// </summary>
        protected override void OnInitParent(in NodeInitContext context)
        {
            _cooldown = context.Properties.GetFixed64(CooldownSecondsProperty, Fixed64.One);
            _result = context.Properties.GetInt64(ResultOnCooldownProperty, 0) == 1
                ? NodeState.Success
                : NodeState.Failure;
        }

        /// <summary>
        /// 未激活或运行中时允许派发检查；冷却门控可在派发前拒绝执行。
        /// </summary>
        protected internal override bool CanExecute()
            => State is NodeState.Inactive or NodeState.Running;

        /// <summary>
        /// 保留已实际执行的子节点结果。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
            => State = childState;

        /// <summary>
        /// 节点运行中且当前时间早于可再次执行的时间时，返回门控结果并标记此次退出不延长冷却。
        /// </summary>
        protected internal override bool TryTickOverride(AbilityKit.BehaviorTree.Execution.ExecutionContext context, out NodeState state)
        {
            if (State == NodeState.Running && context.Time < _readyAt)
            {
                _gateFired = true;
                state = _result;
                return true;
            }

            state = default;
            return false;
        }

        /// <summary>
        /// 冷却门控命中后的停止只清除门控标记。其他停止以当前时间加冷却时长更新可执行时间。
        /// </summary>
        public override void OnStop(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            if (_gateFired)
            {
                _gateFired = false;
                return;
            }

            _readyAt = context.Time + _cooldown;
        }

        /// <summary>
        /// 将下次可执行时间保存为定点数原始整数编码的文本。
        /// </summary>
        public string CaptureState() => _readyAt.RawValue.ToString();

        /// <summary>
        /// 恢复下次可执行时间，不按当前时间重新计时。
        /// </summary>
        public void RestoreState(string payload)
        {
            _readyAt = Fixed64.FromRaw(long.Parse(payload));
        }
    }
}

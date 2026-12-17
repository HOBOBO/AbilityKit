using System;
using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 使用节点专属的确定性随机流，按整数百分比判定成功或失败。
    /// </summary>
    public class ProbabilityNode : ConditionNodeBase
    {
        /// <summary>
        /// 配置成功概率的整数百分比，允许 0 到 100，默认 50。
        /// </summary>
        public const string PercentProperty = "percent";

        private DeterministicRandom _random = null!;
        private long _percent = 50;

        /// <summary>
        /// 保存节点随机流并读取百分比，超出 0 到 100 的配置会被拒绝。
        /// </summary>
        public override void OnInit(in NodeInitContext context)
        {
            _random = context.Random;
            _percent = context.Properties.GetInt64(PercentProperty, 50);
            if (_percent is < 0 or > 100)
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：概率必须在 [0,100] 范围内。");
        }

        /// <summary>
        /// 抽取一个 0 到 99 的整数并判断是否小于配置值；概率为 0 或 100 时仍消耗一次抽样。
        /// </summary>
        protected override bool Validate(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
            => _random.NextInt32(0, 100) < (int)_percent;
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 判断键名是否在黑板声明中出现，不判断该键是否已写入或是否有非默认值。
    /// </summary>
    public class BlackboardHasKeyNode : ConditionNodeBase, ConditionDependencyProvider
    {
        /// <summary>
        /// 配置要检查的黑板键名，不能为空。
        /// </summary>
        public const string KeyProperty = "key";

        private string _key = "";

        /// <summary>
        /// 返回空依赖列表；键声明在黑板实例生命周期内不变，黑板值变化不触发本条件重评估。
        /// </summary>
        public IReadOnlyList<string> BlackboardDependencies => Array.Empty<string>();

        /// <summary>
        /// 保存待查键名；空键名视为配置错误，未声明的非空键仍可用于条件判定。
        /// </summary>
        public override void OnInit(in NodeInitContext context)
        {
            _key = context.Properties.GetString(KeyProperty, "");
            if (string.IsNullOrEmpty(_key))
                throw new InvalidOperationException($"行为树节点 '{context.Definition.Id}'：检查黑板键时必须指定键名。");
        }

        /// <summary>
        /// 查询键名是否已在当前黑板声明中定义，不读取对应值。
        /// </summary>
        protected override bool Validate(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
            => context.Blackboard.Schema.TryGetType(_key, out _);
    }
}

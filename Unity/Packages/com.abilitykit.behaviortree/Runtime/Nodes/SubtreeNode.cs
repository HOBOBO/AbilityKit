using System;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 在定义中引用另一棵树，由 <see cref="TreeCompiler"/> 内联展开并映射黑板键。
    /// 展开后的运行定义不再包含该引用节点；未展开便执行时抛出异常。
    /// </summary>
    public class SubtreeNode : NodeBase
    {
        /// <summary>
        /// 保存被引用树标识的字符串属性名。
        /// </summary>
        public const string TreeIdProperty = "treeId";

        private string _treeId = "";

        /// <summary>
        /// 缓存被引用树标识，供未展开引用误入运行时的错误信息使用。
        /// </summary>
        public override void OnInit(in NodeInitContext context)
        {
            _treeId = context.Properties.GetString(TreeIdProperty, "");
        }

        /// <summary>
        /// 拒绝直接推进尚未展开的子树引用。
        /// </summary>
        /// <exception cref="InvalidOperationException">子树引用未在运行前展开。</exception>
        public override NodeState OnTick(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            throw new InvalidOperationException(
                $"Subtree node '{NodeId}' (treeId='{_treeId}') reached runtime: " +
                "it must be expanded by TreeCompiler before execution.");
        }
    }
}

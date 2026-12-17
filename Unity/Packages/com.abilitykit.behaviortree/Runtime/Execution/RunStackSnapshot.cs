using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 保存一条执行栈上的节点路径，用于恢复当前运行分支。
    /// </summary>
    public sealed class RunStackSnapshot
    {
        /// <summary>
        /// 从栈底到栈顶排列的扁平节点索引，相邻节点须为直接父子关系。
        /// </summary>
        public List<int> NodeIndexes { get; set; } = new();
    }
}

using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 声明一组子树键到父树键的绑定；展开时会将子树对该键的引用映射到父树作用域。
    /// </summary>
    public sealed class SubtreeBlackboardBinding
    {
        /// <summary>
        /// 被引用子树中声明的黑板键名。
        /// </summary>
        public string SubtreeKey { get; set; } = "";
        /// <summary>
        /// 引用节点所在父树中声明的目标黑板键名，类型须与子树键一致。
        /// </summary>
        public string ParentKey { get; set; } = "";
    }

    /// <summary>
    /// 描述单个子树引用实例如何共享或隔离黑板键。
    /// </summary>
    public sealed class SubtreeBlackboardConfiguration
    {
        /// <summary>
        /// 指定未绑定的子树键是否改写到实例的局部命名空间；关闭时沿用共享键名映射。
        /// </summary>
        public bool IsolateUnmappedKeys { get; set; }

        /// <summary>
        /// 显式绑定列表；同一个子树键不能重复绑定。
        /// </summary>
        public List<SubtreeBlackboardBinding> Bindings { get; set; } = new();
    }
}

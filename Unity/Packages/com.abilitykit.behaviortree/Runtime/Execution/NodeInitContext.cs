using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 向节点初始化回调提供运行定义、类型化配置、宿主上下文与节点专属随机流。
    /// </summary>
    /// <remarks>为兼容 Unity 编译环境，属性使用普通设置器而不要求仅初始化设置器。</remarks>
    public struct NodeInitContext
    {
        /// <summary>
        /// 当前实例使用的完整树定义；节点应将其视为只读配置。
        /// </summary>
        public TreeDefinition Tree { get; set; }
        /// <summary>
        /// 正在初始化的节点定义；节点应将其视为只读配置。
        /// </summary>
        public NodeDefinition Definition { get; set; }
        /// <summary>
        /// 当前节点配置的类型化读取器。
        /// </summary>
        public PropertyReader Properties { get; set; }
        /// <summary>
        /// 当前节点在定义中声明的直接子节点数量。
        /// </summary>
        public int ChildCount { get; set; }
        /// <summary>
        /// 创建该节点并提供节点类型描述的注册中心。
        /// </summary>
        public NodeRegistry Registry { get; set; }
        /// <summary>
        /// 由树种子和运行时节点标识派生的节点专属随机流；其推进状态随树快照保存。
        /// </summary>
        public DeterministicRandom Random { get; set; }
        /// <summary>
        /// 与后续生命周期回调共享的树级执行上下文。
        /// </summary>
        public ExecutionContext Context { get; set; }
    }
}

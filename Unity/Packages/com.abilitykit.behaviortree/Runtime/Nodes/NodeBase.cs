namespace AbilityKit.BehaviorTree.Nodes
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 行为树节点实例的基类。运行时初始化节点，并在节点进入、推进和退出执行路径时调用相应回调。
    /// </summary>
    public abstract class NodeBase
    {
        /// <summary>
        /// 运行时分配的节点标识；子树展开后可包含实例路径前缀。
        /// </summary>
        public string NodeId { get; internal set; } = "";
        /// <summary>
        /// 节点当前的执行状态，实例创建时为未激活；运行时及节点实现可更新此状态。
        /// </summary>
        public NodeState State { get; protected internal set; } = NodeState.Inactive;

        /// <summary>
        /// 节点实例创建时接收定义、属性和节点专属随机流。
        /// 每个实例初始化一次；重启树不会再次调用。基类默认不执行操作。
        /// </summary>
        public virtual void OnInit(in NodeInitContext context) { }
        /// <summary>
        /// 节点进入运行栈时调用，适合初始化本轮执行所需的状态；基类默认不执行操作。
        /// </summary>
        public virtual void OnStart(ExecutionContext context) { }
        /// <summary>
        /// 用当前执行上下文推进节点并返回结果；基类默认返回成功。
        /// 需要跨帧继续执行的节点应返回运行中。
        /// </summary>
        public virtual NodeState OnTick(ExecutionContext context) => NodeState.Success;
        /// <summary>
        /// 节点退出运行路径时调用；可根据上下文中的停止原因区分正常完成与中断。基类默认不执行操作。
        /// </summary>
        public virtual void OnStop(ExecutionContext context) { }

    }
}

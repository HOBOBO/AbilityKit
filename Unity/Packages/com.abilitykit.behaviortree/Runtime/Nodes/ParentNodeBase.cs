namespace AbilityKit.BehaviorTree.Nodes
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 父节点基类，向运行时提供子节点派发、子节点结果处理和游标快照接口。
    /// </summary>
    public abstract class ParentNodeBase : NodeBase
    {
        /// <summary>
        /// 初始化时从节点定义取得的直接子节点数量。
        /// </summary>
        protected int ChildCount { get; private set; }
        /// <summary>
        /// 子节点推进游标，初始为 -1；耗尽时可以等于子节点数，不能总当作有效索引。
        /// </summary>
        protected int RunningIndex { get; set; } = -1;

        /// <summary>
        /// 保存直接子节点数后调用父节点初始化扩展点。
        /// </summary>
        public sealed override void OnInit(in NodeInitContext context)
        {
            ChildCount = context.ChildCount;
            OnInitParent(context);
        }

        /// <summary>
        /// 在直接子节点数量已知后初始化派发策略；基类默认不执行操作。
        /// </summary>
        protected virtual void OnInitParent(in NodeInitContext context) { }
        /// <summary>
        /// 判断当前是否还能派发子节点；为真时运行时才会查询下一子节点。
        /// </summary>
        protected internal abstract bool CanExecute();
        /// <summary>
        /// 接收已退出子节点的相对索引和结果，以更新推进游标或父节点状态。
        /// </summary>
        protected internal abstract void OnChildExecuted(int childIndex, NodeState childState);
        /// <summary>
        /// 并行派发时在子分支启动前调用；基类默认不执行操作。
        /// </summary>
        protected internal virtual void OnChildStart() { }
        /// <summary>
        /// 条件触发中止后通知父节点，参数为条件所属分支的相对索引。
        /// 基类默认不处理；子类可据此重置推进策略。
        /// </summary>
        protected internal virtual void OnConditionalAbort(int childIndex) { }
        /// <summary>
        /// 指定子节点是否使用独立的并行分支栈；默认串行推进。
        /// </summary>
        protected internal virtual bool CanRunParallel() => false;
        /// <summary>
        /// 允许父节点根据子节点进度调整运行时给出的状态；默认原样返回。
        /// </summary>
        protected internal virtual NodeState OverrideState(NodeState state) => state;
        /// <summary>
        /// 返回下一次派发的相对子节点索引；默认等于推进游标。
        /// </summary>
        protected internal virtual int CurrentChildIndex => RunningIndex;
        /// <summary>
        /// 捕获推进游标供运行时快照使用；默认返回当前游标。
        /// </summary>
        protected internal virtual int CaptureRunningIndex() => RunningIndex;
        /// <summary>
        /// 恢复快照中的推进游标；默认直接写回，不启动子节点。
        /// </summary>
        protected internal virtual void RestoreRunningIndex(int index) => RunningIndex = index;

    }
}

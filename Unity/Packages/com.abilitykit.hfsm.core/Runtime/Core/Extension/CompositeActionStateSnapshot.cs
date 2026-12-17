

namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 保存复合动作状态的完成与退出标记及根行为进度，不包含时间源或行为配置参数。
    /// </summary>
    public sealed class CompositeActionStateSnapshot
    {
        /// <summary>
        /// 保存标记和结果，根行为快照必须非空。
        /// </summary>
        public CompositeActionStateSnapshot(
            bool exitRequested,
            bool completed,
            ActionBehaviourStatus lastStatus,
            ActionBehaviourSnapshot root)
        {
            ExitRequested = exitRequested;
            Completed = completed;
            LastStatus = lastStatus;
            Root = root ?? throw new System.ArgumentNullException(nameof(root));
        }

        /// <summary>
        /// 捕获时是否记录了等待动作完成的退出请求。
        /// </summary>
        public bool ExitRequested { get; }
        /// <summary>
        /// 捕获时本轮行为是否已完成。
        /// </summary>
        public bool Completed { get; }
        /// <summary>
        /// 捕获时最近记录的动作结果。
        /// </summary>
        public ActionBehaviourStatus LastStatus { get; }
        /// <summary>
        /// 根行为的私有快照，恢复时应交给对应的行为树。
        /// </summary>
        public ActionBehaviourSnapshot Root { get; }
    }
}

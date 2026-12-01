namespace AbilityKit.Timer
{
    /// <summary>
    /// 简单一次性任务接口。
    /// 用于不需要完整状态管理的场景。
    /// </summary>
    public interface ISimpleTask
    {
        /// <summary>
        /// 获取任务是否已经结束。
        /// </summary>
        bool IsDone { get; }

        /// <summary>
        /// 显式执行任务，具体的执行条件由实现定义。
        /// </summary>
        void Execute();

        /// <summary>
        /// 使用给定的秒增量更新任务。
        /// </summary>
        void Update(float deltaTime);
    }
}

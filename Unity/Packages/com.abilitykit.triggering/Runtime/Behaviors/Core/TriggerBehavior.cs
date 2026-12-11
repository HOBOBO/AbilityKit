using AbilityKit.Triggering.Runtime.Config.Plans;

namespace AbilityKit.Triggering.Runtime.Behavior
{
    /// <summary>
    /// 触发器行为接口（运行时执行逻辑）
    /// </summary>
    public interface ITriggerBehavior
    {
        /// <summary>
        /// 创建行为时提供的计划配置；不代表运行状态。
        /// </summary>
        ITriggerPlanConfig Config { get; }
        /// <summary>
        /// 按当前行为上下文判断是否满足执行条件，不运行计划动作。
        /// </summary>
        bool Evaluate(IBehaviorContext context);
        /// <summary>
        /// 使用当前上下文执行行为，并以返回值报告结果。
        /// </summary>
        BehaviorExecutionResult Execute(IBehaviorContext context);
    }

    /// <summary>
    /// 简单触发器行为（瞬时完成）
    /// </summary>
    public interface ISimpleTriggerBehavior : ITriggerBehavior
    {
    }

    /// <summary>
    /// 可调度的触发器行为（支持延迟、周期等）
    /// </summary>
    public interface ISchedulableBehavior : ITriggerBehavior
    {
        /// <summary>
        /// 当前生命周期状态，由行为自己的推进方法更新。
        /// </summary>
        EBehaviorState State { get; }
        /// <summary>
        /// 本行为累计推进的毫秒数。
        /// </summary>
        long ElapsedMs { get; }

        /// <summary>
        /// 以给定上下文开始由宿主推进的行为。
        /// </summary>
        void Begin(IBehaviorContext context);
        /// <summary>
        /// 使用传入的毫秒增量推进当前状态及到期动作。
        /// </summary>
        void Update(float deltaTimeMs, IBehaviorContext context);
        /// <summary>
        /// 将行为置于暂停状态或在不允许暂停时保持原状。
        /// </summary>
        void Pause();
        /// <summary>
        /// 恢复行为的运行状态，不在调用处补跑时间。
        /// </summary>
        void Resume();
        /// <summary>
        /// 请求终止当前行为；原因用于调用方诊断。
        /// </summary>
        void Interrupt(string reason);

        /// <summary>
        /// 记录该行为支持恢复的调度进度，不保存执行委托。
        /// </summary>
        BehaviorSnapshot CreateSnapshot();
        /// <summary>
        /// 以传入快照重置已有行为的进度，不创建或执行子节点。
        /// </summary>
        void RestoreFromSnapshot(BehaviorSnapshot snapshot);
    }

    /// <summary>
    /// 组合行为接口
    /// </summary>
    public interface ICompositeBehavior : ITriggerBehavior
    {
        /// <summary>
        /// 当前子行为个数，对应有效索引范围。
        /// </summary>
        int ChildCount { get; }
        /// <summary>
        /// 按从零开始的索引取得子行为。
        /// </summary>
        ITriggerBehavior GetChild(int index);
        /// <summary>
        /// 将子行为追加到组合节点的执行序列。
        /// </summary>
        void AddChild(ITriggerBehavior child);
        /// <summary>
        /// 移除组合节点中的全部子行为引用。
        /// </summary>
        void ClearChildren();
    }
}

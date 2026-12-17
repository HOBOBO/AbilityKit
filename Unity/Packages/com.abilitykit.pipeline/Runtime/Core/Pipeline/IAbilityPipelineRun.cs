namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 一次管线运行的控制句柄。运行对象是一次性的，进入已完成或失败终态后调用控制方法应保持幂等。
    /// </summary>
    /// <typeparam name="TCtx">管线上文类型。</typeparam>
    public interface IAbilityPipelineRun<TCtx> : IPipelineRunControl
        where TCtx : IAbilityPipelineContext
    {
        /// <summary>
        /// 本次运行绑定的上下文。
        /// </summary>
        TCtx Context { get; }

        /// <summary>
        /// 当前正在执行或最近执行的阶段 ID。
        /// </summary>
        AbilityPipelinePhaseId CurrentPhaseId { get; }

        /// <summary>
        /// 以调用方提供的秒数推进当前运行。终态不再推进；已请求取消时先结束运行，即使当前已暂停。
        /// </summary>
        void Tick(float deltaTime);

        /// <summary>
        /// 本次运行持有的阶段列表；运行释放后不应继续访问或保留该列表。
        /// </summary>
        System.Collections.Generic.IReadOnlyList<IAbilityPipelinePhase<TCtx>> Phases { get; }

        /// <summary>
        /// 当前顶层阶段的游标索引；是否有活动阶段应另查 HasCurrentPhase。
        /// </summary>
        int CurrentPhaseIndex { get; }
        /// <summary>
        /// 指示运行是否持有当前阶段实例，不等价于游标在列表范围内。
        /// </summary>
        bool HasCurrentPhase { get; }
        /// <summary>
        /// 指示是否已设置取消请求；不表示终态清理已经完成。
        /// </summary>
        bool IsCancelled { get; }

        /// <summary>
        /// 在运行中设置顶层阶段游标以及暂停和取消标记，不调用阶段或管线生命周期回调。索引须在阶段列表内。
        /// </summary>
        void SetExecutionPosition(int phaseIndex, bool hasCurrentPhase, bool isPaused, bool isCancelled);

        /// <summary>
        /// 注销运行并归还阶段列表，不走正常完成或失败流程，也不调用上下文的结束回调。
        /// </summary>
        void Release();
    }
}

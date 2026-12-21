namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 一次管线运行的控制句柄；进入已完成或失败终态后不能用它重新启动运行。
    /// </summary>
    /// <typeparam name="TCtx">管线上文类型。</typeparam>
    public interface IAbilityPipelineRun<TCtx> : IPipelineRunControl
        where TCtx : IAbilityPipelineContext
    {
        /// <summary>
        /// 本次运行绑定的上下文，不是终态快照；正常结束时可能被管线重置或回收到对象池。
        /// </summary>
        TCtx Context { get; }

        /// <summary>
        /// 上下文当前记录的阶段标识；不表示此刻仍有活动阶段，也不保证在终态继续保留。
        /// </summary>
        AbilityPipelinePhaseId CurrentPhaseId { get; }

        /// <summary>
        /// 以调用方提供的秒数推进当前运行。终态不再推进；已请求取消时先结束运行，即使当前已暂停。
        /// </summary>
        /// <param name="deltaTime">本次推进的时间增量，单位为秒。</param>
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
        /// 直接设置顶层阶段游标、活动阶段及暂停和取消标记，不调用阶段或管线生命周期回调。
        /// </summary>
        /// <param name="phaseIndex">顶层阶段索引，即使没有活动阶段也须指向列表内的位置。</param>
        /// <param name="hasCurrentPhase">是否将该索引处的阶段绑定为活动阶段。</param>
        /// <param name="isPaused">是否暂停常规推进。</param>
        /// <param name="isCancelled">是否标记为待取消；后续推进时处理。</param>
        /// <exception cref="System.InvalidOperationException">运行已不处于执行状态。</exception>
        /// <exception cref="System.ArgumentOutOfRangeException">索引不在阶段列表内。</exception>
        void SetExecutionPosition(int phaseIndex, bool hasCurrentPhase, bool isPaused, bool isCancelled);

        /// <summary>
        /// 将仍在执行的句柄标为失败，注销运行并归还阶段列表；不触发正常完成或失败流程，也不释放业务上下文。
        /// </summary>
        /// <remarks>调用方负责显式释放后的业务上下文清理；对已结束的句柄再次调用不执行清理。</remarks>
        void Release();
    }
}

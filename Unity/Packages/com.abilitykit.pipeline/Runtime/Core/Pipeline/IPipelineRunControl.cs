namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 非泛型的管线运行控制面，供不掌握具体上下文类型的调试工具使用。
    /// </summary>
    public interface IPipelineRunControl : IPipelineInterruptible
    {
        /// <summary>
        /// 返回运行当前生命周期状态；暂停与取消请求由独立标记表示。
        /// </summary>
        EAbilityPipelineState State { get; }
        /// <summary>
        /// 指示运行是否暂停常规推进。
        /// </summary>
        bool IsPaused { get; }
        /// <summary>
        /// 暂停仍在执行且尚未暂停的运行；重复暂停不重新发出通知。
        /// </summary>
        void Pause();
        /// <summary>
        /// 恢复仍在执行且已暂停的运行；不立即推进阶段。
        /// </summary>
        void Resume();
        /// <summary>
        /// 设置取消请求，由后续推进检查处理，不立即调用阶段中断回调。
        /// </summary>
        void Cancel();
    }
}

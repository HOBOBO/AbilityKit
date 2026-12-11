namespace AbilityKit.Triggering.Runtime.Config.Cue
{
    /// <summary>
    /// Cue 配置接口（静态配置数据）。
    /// 框架层只暴露通用的 CueId / PrimaryAssetId / SecondaryAssetId / ExtraData 语义，不绑定具体表现业务字段。
    /// </summary>
    public interface ICueConfig
    {
        /// <summary>
        /// 决定如何解释表现描述；无表现时不创建 Cue。
        /// </summary>
        ECueKind Kind { get; }
        /// <summary>
        /// 描述属于整个触发器还是其中的单个动作。
        /// </summary>
        ECueLevel Level { get; }
        /// <summary>
        /// 交给宿主表现层解析的标识，不是动作或事件 ID。
        /// </summary>
        string CueId { get; }
        /// <summary>
        /// 主资源的可选标识；不持有已加载资源。
        /// </summary>
        string PrimaryAssetId { get; }
        /// <summary>
        /// 附加资源的可选标识；与主资源独立传递。
        /// </summary>
        string SecondaryAssetId { get; }
        /// <summary>
        /// 透传给宿主的附加描述文本。
        /// </summary>
        string ExtraData { get; }
        /// <summary>
        /// 判断是否有可用的表现配置，而不是检查资源是否存在。
        /// </summary>
        bool IsEmpty { get; }
    }
}

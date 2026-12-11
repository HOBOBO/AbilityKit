using System;

namespace AbilityKit.Triggering.Runtime.Config.Cue
{
    /// <summary>
    /// Cue 配置实现（静态配置数据）。
    /// 只表达通用 cue 分类、模板/资源标识与扩展载荷，不包含具体表现业务字段。
    /// </summary>
    [Serializable]
    public struct CueConfig : ICueConfig
    {
        /// <summary>
        /// 决定如何解释表现描述；无表现时不创建 Cue。
        /// </summary>
        public ECueKind Kind { get; set; }
        /// <summary>
        /// 描述属于整个触发器还是其中的单个动作。
        /// </summary>
        public ECueLevel Level { get; set; }
        /// <summary>
        /// 交给宿主表现层解析的标识，不是动作或事件 ID。
        /// </summary>
        public string CueId { get; set; }
        /// <summary>
        /// 主资源的可选标识；不持有已加载资源。
        /// </summary>
        public string PrimaryAssetId { get; set; }
        /// <summary>
        /// 附加资源的可选标识；与主资源独立传递。
        /// </summary>
        public string SecondaryAssetId { get; set; }
        /// <summary>
        /// 透传给宿主的附加描述文本。
        /// </summary>
        public string ExtraData { get; set; }

        /// <summary>
        /// 创建明确不启用表现的描述。
        /// </summary>
        public static CueConfig None => new CueConfig { Kind = ECueKind.None };

        /// <summary>
        /// 装配表现描述的分类、层级和资源标识，不加载资源。
        /// </summary>
        public static CueConfig Create(
            ECueKind kind,
            string cueId = null,
            string primaryAssetId = null,
            string secondaryAssetId = null,
            string extraData = null,
            ECueLevel level = ECueLevel.Trigger) => new CueConfig
        {
            Kind = kind,
            Level = level == ECueLevel.None ? ECueLevel.Trigger : level,
            CueId = cueId,
            PrimaryAssetId = primaryAssetId,
            SecondaryAssetId = secondaryAssetId,
            ExtraData = extraData
        };

        /// <summary>
        /// 创建描述型 Cue；默认属于触发器级表现。
        /// </summary>
        public static CueConfig Descriptor(string cueId, string primaryAssetId = null, string secondaryAssetId = null, string extraData = null, ECueLevel level = ECueLevel.Trigger) => new CueConfig
        {
            Kind = ECueKind.Descriptor,
            Level = level == ECueLevel.None ? ECueLevel.Trigger : level,
            CueId = cueId,
            PrimaryAssetId = primaryAssetId,
            SecondaryAssetId = secondaryAssetId,
            ExtraData = extraData
        };

        /// <summary>
        /// 创建作用于单个动作的描述型 Cue。
        /// </summary>
        public static CueConfig Behavior(string cueId, string primaryAssetId = null, string secondaryAssetId = null, string extraData = null) =>
            Descriptor(cueId, primaryAssetId, secondaryAssetId, extraData, ECueLevel.Behavior);

        /// <summary>
        /// 判断是否有可用的表现配置，而不是检查资源是否存在。
        /// </summary>
        public bool IsEmpty =>
            Kind == ECueKind.None &&
            string.IsNullOrEmpty(CueId) &&
            string.IsNullOrEmpty(PrimaryAssetId) &&
            string.IsNullOrEmpty(SecondaryAssetId) &&
            string.IsNullOrEmpty(ExtraData);
    }
}

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 触发器溯源信息
    /// 用于追踪事件来源和执行链路
    /// 注：业务来源类型（如 Skill/Buff/Item）应由业务层自行定义，核心包保持通用
    /// </summary>
    public readonly struct TriggerSourceInfo
    {
        /// <summary>
        /// 来源标识类型（由业务层定义，如 1=Skill, 2=Buff, 3=Item）
        /// </summary>
        public readonly int SourceTypeId;

        /// <summary>
        /// 来源标识（如技能ID、BuffID、系统名称等）
        /// </summary>
        public readonly int SourceId;

        /// <summary>
        /// 来源名称（用于调试显示）
        /// </summary>
        public readonly string SourceName;

        /// <summary>
        /// 触发来源的实体ID
        /// </summary>
        public readonly int EntityId;

        /// <summary>
        /// 父级溯源信息的深度（用于追踪嵌套事件）
        /// </summary>
        public readonly int ParentDepth;

        /// <summary>
        /// 递归深度
        /// </summary>
        public readonly int Depth;

        /// <summary>
        /// 构造来源描述；原样保存调用方提供的标识和深度。
        /// </summary>
        public TriggerSourceInfo(int sourceTypeId, int sourceId, string sourceName, int entityId, int parentDepth, int depth)
        {
            SourceTypeId = sourceTypeId;
            SourceId = sourceId;
            SourceName = sourceName;
            EntityId = entityId;
            ParentDepth = parentDepth;
            Depth = depth;
        }

        /// <summary>
        /// 创建一个新的溯源信息，增加深度
        /// </summary>
        public TriggerSourceInfo WithDepth(int additionalDepth = 1)
        {
            return new TriggerSourceInfo(SourceTypeId, SourceId, SourceName, EntityId, Depth, Depth + additionalDepth);
        }

        /// <summary>
        /// 创建顶级溯源信息
        /// </summary>
        public static TriggerSourceInfo CreateRoot(int sourceTypeId, int sourceId, string sourceName, int entityId)
        {
            return new TriggerSourceInfo(sourceTypeId, sourceId, sourceName, entityId, -1, 0);
        }

        /// <summary>
        /// 创建未知来源的溯源信息
        /// </summary>
        public static TriggerSourceInfo CreateUnknown()
        {
            return new TriggerSourceInfo(0, 0, "Unknown", 0, -1, 0);
        }
    }
}

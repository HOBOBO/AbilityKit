namespace AbilityKit.Ability.Share.Impl.Pipeline
{
    /// <summary>
    /// 技能管线阶段及调用方在执行上下文中交换时间轴数据时使用的键；具体值类型由接入方约定。
    /// </summary>
    public static class AbilityPipelineSharedKeys
    {
        /// <summary>
        /// 存放时间轴阶段要播放的技能资源数据对象，不是资源标识或路径。
        /// </summary>
        public const string TimelineAssetDto = "ability.timeline.assetDto";

        /// <summary>
        /// 存放时间轴播放器用来按片段类型查找处理器的注册表。
        /// </summary>
        public const string TimelineRegistry = "ability.timeline.registry";

        /// <summary>
        /// 存放播放器的事件接收器，可由调用方提供，也可由时间轴阶段绑定到事件缓冲区。
        /// </summary>
        public const string TimelineSink = "ability.timeline.sink";

        /// <summary>
        /// 存放供调用方读取的时间轴事件缓冲区；提供自定义接收器时不保证创建缓冲区。
        /// </summary>
        public const string TimelineEventBuffer = "ability.timeline.eventBuffer";
    }
}

namespace AbilityKit.Triggering.Eventing
{
    /// <summary>
    /// 指定事件在发布时执行，还是由宿主显式推进。
    /// </summary>
    public enum EEventDispatchMode
    {
        /// <summary>
        /// 先入队，直到宿主调用推进方法才派发。
        /// </summary>
        Queued = 0,
        /// <summary>
        /// 在发布调用内同步派发。
        /// </summary>
        Immediate = 1,
    }

    /// <summary>
    /// 构造总线时读取的设置；零初始化选中排队模式，不等同于默认推荐设置。
    /// </summary>
    public readonly struct EventBusOptions
    {
        /// <summary>
        /// 构造后固定的派发模式。
        /// </summary>
        public readonly EEventDispatchMode DispatchMode;
        /// <summary>
        /// 单次排队推进最多扫描通道的轮数；非正数在推进时按一轮处理。
        /// </summary>
        public readonly int MaxFlushPasses;

        /// <summary>
        /// 保存模式与上限，不在构造时归一化轮数。
        /// </summary>
        public EventBusOptions(EEventDispatchMode dispatchMode, int maxFlushPasses)
        {
            DispatchMode = dispatchMode;
            MaxFlushPasses = maxFlushPasses;
        }

        /// <summary>
        /// 默认使用立即派发；轮数配置不影响该模式。
        /// </summary>
        public static EventBusOptions Default => new EventBusOptions(EEventDispatchMode.Immediate, 1024);
    }
}

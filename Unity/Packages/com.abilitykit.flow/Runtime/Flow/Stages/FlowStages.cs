using System.Collections.Generic;

namespace AbilityKit.Ability.Flow.Stages
{
    /// <summary>
    /// 提供约定的流程阶段键及默认执行与收尾顺序。
    /// </summary>
    public static class FlowStages
    {
        /// <summary>
        /// 进入前阶段键，用于在主体进入前安排节点。
        /// </summary>
        public static readonly FlowStageKey PreEnter = new FlowStageKey("pre_enter");
        /// <summary>
        /// 主体进入阶段键。
        /// </summary>
        public static readonly FlowStageKey Enter = new FlowStageKey("enter");
        /// <summary>
        /// 进入后阶段键，位于默认运行阶段之前。
        /// </summary>
        public static readonly FlowStageKey PostEnter = new FlowStageKey("post_enter");

        /// <summary>
        /// 主体运行阶段键，位于默认执行段末尾。
        /// </summary>
        public static readonly FlowStageKey Running = new FlowStageKey("running");

        /// <summary>
        /// 退出前阶段键，位于默认收尾段开头。
        /// </summary>
        public static readonly FlowStageKey PreExit = new FlowStageKey("pre_exit");
        /// <summary>
        /// 主体退出阶段键。
        /// </summary>
        public static readonly FlowStageKey Exit = new FlowStageKey("exit");
        /// <summary>
        /// 退出后阶段键，位于默认收尾段末尾。
        /// </summary>
        public static readonly FlowStageKey PostExit = new FlowStageKey("post_exit");

        /// <summary>
        /// 按进入前、进入、进入后、运行、退出前、退出、退出后排列的完整顺序。
        /// </summary>
        public static IReadOnlyList<FlowStageKey> DefaultOrder { get; } = new List<FlowStageKey>
        {
            PreEnter,
            Enter,
            PostEnter,
            Running,
            PreExit,
            Exit,
            PostExit
        };

        /// <summary>
        /// 默认执行段依次包含进入前、进入、进入后和运行。
        /// </summary>
        public static IReadOnlyList<FlowStageKey> DefaultTryOrder { get; } = new List<FlowStageKey>
        {
            PreEnter,
            Enter,
            PostEnter,
            Running
        };

        /// <summary>
        /// 默认收尾段依次包含退出前、退出和退出后。
        /// </summary>
        public static IReadOnlyList<FlowStageKey> DefaultFinallyOrder { get; } = new List<FlowStageKey>
        {
            PreExit,
            Exit,
            PostExit
        };
    }
}

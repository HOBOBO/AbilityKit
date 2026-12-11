using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Config.Actions;
using AbilityKit.Triggering.Runtime.Config.Cue;
using AbilityKit.Triggering.Runtime.Config.Predicates;
using AbilityKit.Triggering.Runtime.Config.Schedule;

namespace AbilityKit.Triggering.Runtime.Config.Plans
{
    /// <summary>
    /// 触发器计划配置（静态配置数据，可序列化）
    /// </summary>
    public interface ITriggerPlanConfig
    {
        /// <summary>
        /// 用于计划检索和运行诊断的规则标识。
        /// </summary>
        int TriggerId { get; }
        /// <summary>
        /// 绑定事件时使用的数值标识。
        /// </summary>
        int EventId { get; }
        /// <summary>
        /// 配置中的事件名称，可辅助解析，不代表已有订阅。
        /// </summary>
        string EventName { get; }
        /// <summary>
        /// 参与事件内排序的阶段，较小阶段先执行。
        /// </summary>
        int Phase { get; }
        /// <summary>
        /// 同一阶段内的优先级，较高优先级先执行。
        /// </summary>
        int Priority { get; }
        /// <summary>
        /// 动作完成后请求阻挡后续低优先级触发器的阈值。
        /// </summary>
        int InterruptPriority { get; }
        /// <summary>
        /// 控制计划是否进入动作的条件描述，不在此处求值。
        /// </summary>
        IPredicateConfig Predicate { get; }
        /// <summary>
        /// 按配置顺序保存动作，转换前不解析动作委托。
        /// </summary>
        IReadOnlyList<IActionCallConfig> Actions { get; }
        /// <summary>
        /// 可选的计划调度描述；构造配置不会登记调度。
        /// </summary>
        IScheduleConfig Schedule { get; }
        /// <summary>
        /// 整个触发器的可选表现描述。
        /// </summary>
        ICueConfig Cue { get; }
        /// <summary>
        /// 区分全局配置与需要绑定所有者的配置。
        /// </summary>
        TriggerPlanScope Scope { get; }
    }
}

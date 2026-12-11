using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Config.Actions;
using AbilityKit.Triggering.Runtime.Config.Cue;
using AbilityKit.Triggering.Runtime.Config.Predicates;
using AbilityKit.Triggering.Runtime.Config.Schedule;

namespace AbilityKit.Triggering.Runtime.Config.Plans
{
    /// <summary>
    /// 触发器计划配置实现（静态配置数据）
    /// </summary>
    [Serializable]
    public class TriggerPlanConfig : ITriggerPlanConfig
    {
        /// <summary>
        /// 用于计划检索和运行诊断的规则标识。
        /// </summary>
        public int TriggerId { get; set; }
        /// <summary>
        /// 绑定事件时使用的数值标识。
        /// </summary>
        public int EventId { get; set; }
        /// <summary>
        /// 配置中的事件名称，可辅助解析，不代表已有订阅。
        /// </summary>
        public string EventName { get; set; }
        /// <summary>
        /// 参与事件内排序的阶段，较小阶段先执行。
        /// </summary>
        public int Phase { get; set; }
        /// <summary>
        /// 同一阶段内的优先级，较高优先级先执行。
        /// </summary>
        public int Priority { get; set; }
        /// <summary>
        /// 动作完成后请求阻挡后续低优先级触发器的阈值。
        /// </summary>
        public int InterruptPriority { get; set; }
        /// <summary>
        /// 控制计划是否进入动作的条件描述，不在此处求值。
        /// </summary>
        public IPredicateConfig Predicate { get; set; }
        /// <summary>
        /// 按配置顺序保存动作，转换前不解析动作委托。
        /// </summary>
        public List<ActionCallConfig> Actions { get; set; }
        /// <summary>
        /// 可选的计划调度描述；构造配置不会登记调度。
        /// </summary>
        public ScheduleConfig Schedule { get; set; }
        /// <summary>
        /// 整个触发器的可选表现描述。
        /// </summary>
        public CueConfig Cue { get; set; }
        /// <summary>
        /// 区分全局配置与需要绑定所有者的配置。
        /// </summary>
        public TriggerPlanScope Scope { get; set; }

        IReadOnlyList<IActionCallConfig> ITriggerPlanConfig.Actions =>
            Actions != null ? Actions.ConvertAll<IActionCallConfig>(a => a) : null;
        IScheduleConfig ITriggerPlanConfig.Schedule => Schedule;
        ICueConfig ITriggerPlanConfig.Cue => Cue;
        TriggerPlanScope ITriggerPlanConfig.Scope => Scope;

        /// <summary>
        /// 建立带指定事件身份和排序信息的计划配置，不注册事件。
        /// </summary>
        public static TriggerPlanConfig Create(
            int triggerId,
            int eventId,
            int phase = 0,
            int priority = 0,
            int interruptPriority = 0)
        {
            return new TriggerPlanConfig
            {
                TriggerId = triggerId,
                EventId = eventId,
                Phase = phase,
                Priority = priority,
                InterruptPriority = interruptPriority,
                Predicate = NonePredicateConfig.Instance,
                Actions = new List<ActionCallConfig>(),
                Schedule = ScheduleConfig.Transient,
                Cue = CueConfig.None,
                Scope = TriggerPlanScope.Global
            };
        }

        /// <summary>
        /// 在当前配置上设置条件并返回该实例。
        /// </summary>
        public TriggerPlanConfig WithPredicate(IPredicateConfig predicate)
        {
            Predicate = predicate;
            return this;
        }

        /// <summary>
        /// 将动作列表替换为按传入顺序构造的新列表，再返回当前配置实例。
        /// </summary>
        public TriggerPlanConfig WithActions(params ActionCallConfig[] actions)
        {
            Actions = new List<ActionCallConfig>(actions);
            return this;
        }

        /// <summary>
        /// 在当前配置上设置调度描述并返回该实例。
        /// </summary>
        public TriggerPlanConfig WithSchedule(ScheduleConfig schedule)
        {
            Schedule = schedule;
            return this;
        }

        /// <summary>
        /// 在当前配置上设置表现描述并返回该实例。
        /// </summary>
        public TriggerPlanConfig WithCue(CueConfig cue)
        {
            Cue = cue;
            return this;
        }

        /// <summary>
        /// 在当前配置上设置所有者范围并返回该实例。
        /// </summary>
        public TriggerPlanConfig WithScope(TriggerPlanScope scope)
        {
            Scope = scope;
            return this;
        }
    }

    /// <summary>
    /// 空条件配置（单例）
    /// </summary>
    [Serializable]
    public class NonePredicateConfig : IPredicateConfig
    {
        /// <summary>
        /// 复用的无条件配置，不保存事件或执行状态。
        /// </summary>
        public static NonePredicateConfig Instance { get; } = new NonePredicateConfig();
        private NonePredicateConfig() { }
        
        /// <summary>
        /// 始终为空条件，不要求解析条件委托。
        /// </summary>
        public bool IsEmpty => true;
        /// <summary>
        /// 标识该配置没有需要求值的条件。
        /// </summary>
        public EPredicateKind Kind => EPredicateKind.None;
    }
}

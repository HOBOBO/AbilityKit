using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;

namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 默认效果事件的载荷，保留来源、目标及实例引用，并在构造时复制实例的计时与层数。
    /// </summary>
    public readonly struct EffectEventArgs
    {
        /// <summary>
        /// 记录本次操作的来源、目标和实例；实例为空时，定义为空且数值字段为零。
        /// </summary>
        public EffectEventArgs(object source, object target, EffectInstance instance)
        {
            Source = source;
            Target = target;
            Spec = instance?.Spec;
            Instance = instance;
            InstanceId = instance != null ? instance.Id : 0;
            StackCount = instance != null ? instance.StackCount : 0;
            ElapsedSeconds = instance != null ? instance.ElapsedSeconds : 0f;
            RemainingSeconds = instance != null ? instance.RemainingSeconds : 0f;
        }

        /// <summary>
        /// 发布方提供的效果来源对象。
        /// </summary>
        public object Source { get; }
        /// <summary>
        /// 发布方提供的效果目标对象。
        /// </summary>
        public object Target { get; }
        /// <summary>
        /// 从实例取得的效果定义引用；无实例时为空。
        /// </summary>
        public GameplayEffectSpec Spec { get; }
        /// <summary>
        /// 效果实例引用，不是实例状态的深拷贝；保留引用不能据此判断效果仍然活动。
        /// </summary>
        public EffectInstance Instance { get; }
        /// <summary>
        /// 构造时记录的容器内实例标识；无实例时为零。
        /// </summary>
        public int InstanceId { get; }
        /// <summary>
        /// 构造时记录的实例层数；后续实例变更不会改变此值。
        /// </summary>
        public int StackCount { get; }
        /// <summary>
        /// 构造时记录的已流逝秒数。
        /// </summary>
        public float ElapsedSeconds { get; }
        /// <summary>
        /// 构造时记录的剩余秒数；非限时效果沿用实例的负一标记。
        /// </summary>
        public float RemainingSeconds { get; }
    }

    /// <summary>
    /// 提供默认效果事件的稳定名称和强类型事件键；事件何时发布由效果容器决定。
    /// </summary>
    public static class EffectTriggering
    {
        /// <summary>
        /// 供订阅与触发绑定使用的默认效果事件名称。
        /// </summary>
        public static class EventNames
        {
            /// <summary>
            /// 效果通过应用要求并分配实例后的事件名称。
            /// </summary>
            public const string Apply = "effect.apply";
            /// <summary>
            /// 效果执行一次周期回调的事件名称，与帧推进次数不同。
            /// </summary>
            public const string Tick = "effect.tick";
            /// <summary>
            /// 效果实例从活动列表移除时的事件名称。
            /// </summary>
            public const string Remove = "effect.remove";
        }

        /// <summary>
        /// 从稳定名称派生的事件总线订阅键，载荷为效果事件参数。
        /// </summary>
        public static class Events
        {
            /// <summary>
            /// 应用事件键；容器在授予目标标签及调用组件前尝试发布。
            /// </summary>
            public static readonly EventKey<EffectEventArgs> Apply = Create(EventNames.Apply);
            /// <summary>
            /// 周期事件键；容器在每次周期组件回调前尝试发布。
            /// </summary>
            public static readonly EventKey<EffectEventArgs> Tick = Create(EventNames.Tick);
            /// <summary>
            /// 移除事件键；容器在摘除活动实例后、执行表现和组件清理前尝试发布。
            /// </summary>
            public static readonly EventKey<EffectEventArgs> Remove = Create(EventNames.Remove);

            private static EventKey<EffectEventArgs> Create(string eventName)
            {
                return new EventKey<EffectEventArgs>(StableStringId.Get("event:" + eventName));
            }
        }
    }
}

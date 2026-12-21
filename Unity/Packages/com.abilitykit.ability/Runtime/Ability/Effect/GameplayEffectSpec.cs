using System;
using System.Collections.Generic;
using AbilityKit.GameplayTags;
using GameplayTagRequirements = AbilityKit.GameplayTags.GameplayTagRequirements;
using GameplayTagContainer = AbilityKit.GameplayTags.GameplayTagContainer;

namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 描述效果的生命周期、目标标签要求及执行组件列表；实例计时与状态由效果实例保存。
    /// </summary>
    public sealed class GameplayEffectSpec
    {
        /// <summary>
        /// 构造可复用的效果定义，按给定顺序保留组件列表，不复制传入的标签容器或组件列表。
        /// </summary>
        /// <param name="durationPolicy">实例生命周期策略。</param>
        /// <param name="durationSeconds">限时效果的时长，单位为秒。</param>
        /// <param name="periodSeconds">周期执行间隔（秒）；非正值禁用周期。</param>
        /// <param name="applicationRequirements">创建实例前检查的目标标签要求。</param>
        /// <param name="grantedTags">应用时授予、移除时撤回的目标标签；可为空。</param>
        /// <param name="components">按顺序接收生命周期回调的组件；空引用按空列表处理。</param>
        /// <param name="executePeriodicOnApply">周期效果是否在应用时额外立即执行一次。</param>
        /// <param name="cue">可选的效果表现回调。</param>
        public GameplayEffectSpec(
            EffectDurationPolicy durationPolicy,
            float durationSeconds,
            float periodSeconds,
            GameplayTagRequirements applicationRequirements,
            GameplayTagContainer grantedTags,
            IReadOnlyList<IEffectComponent> components,
            bool executePeriodicOnApply = false,
            IGameplayEffectCue cue = null)
        {
            DurationPolicy = durationPolicy;
            DurationSeconds = durationSeconds;
            PeriodSeconds = periodSeconds;
            ApplicationRequirements = applicationRequirements;
            GrantedTags = grantedTags;
            Components = components ?? Array.Empty<IEffectComponent>();
            ExecutePeriodicOnApply = executePeriodicOnApply;
            Cue = cue;
        }

        /// <summary>
        /// 实例采用的生命周期策略。
        /// </summary>
        public EffectDurationPolicy DurationPolicy { get; }
        /// <summary>
        /// 配置的持续时间，单位为秒；只有限时效果以此初始化倒计时。
        /// </summary>
        public float DurationSeconds { get; }
        /// <summary>
        /// 配置的周期执行间隔，单位为秒；非正值不进入周期执行。
        /// </summary>
        public float PeriodSeconds { get; }
        /// <summary>
        /// 控制非瞬时且启用周期的效果是否在应用结束时立即执行一次，不改变后续周期间隔。
        /// </summary>
        public bool ExecutePeriodicOnApply { get; }

        /// <summary>
        /// 效果实例创建前对目标标签进行的要求检查。
        /// </summary>
        public GameplayTagRequirements ApplicationRequirements { get; }
        /// <summary>
        /// 应用后加入目标、移除时撤回的标签容器；没有配置时可为空。
        /// </summary>
        public GameplayTagContainer GrantedTags { get; }

        /// <summary>
        /// 可选的表现实现；未提供时，效果容器使用无操作实现。
        /// </summary>
        public IGameplayEffectCue Cue { get; }

        /// <summary>
        /// 按声明顺序接收应用、周期和移除回调的组件列表；容器跳过空元素。
        /// </summary>
        public IReadOnlyList<IEffectComponent> Components { get; }
    }
}

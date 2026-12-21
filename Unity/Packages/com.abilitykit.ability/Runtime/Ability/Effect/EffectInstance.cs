using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 保存单次效果应用的定义引用、运行计时和组件状态。
    /// 内部使用 Q32.32 定点原始值推进，公开秒数属性是供读取的浮点视图。
    /// </summary>
    public sealed class EffectInstance
    {
        internal EffectInstance(int id, GameplayEffectSpec spec)
        {
            Id = id;
            Spec = spec ?? throw new ArgumentNullException(nameof(spec));

            _elapsedRaw = 0L;
            _remainingRaw = spec.DurationPolicy == EffectDurationPolicy.Duration
                ? Fixed64.FromSingle(System.Math.Max(0f, spec.DurationSeconds)).RawValue
                : Fixed64.FromSingle(-1f).RawValue;
            _nextTickRaw = spec.PeriodSeconds > 0f
                ? Fixed64.FromSingle(System.Math.Max(0f, spec.PeriodSeconds)).RawValue
                : Fixed64.FromSingle(-1f).RawValue;

            StackCount = 1;
            State = new Dictionary<object, object>();
        }

        /// <summary>
        /// 当前容器分配的实例标识；不是全局效果标识，也不是配置编号。
        /// </summary>
        public int Id { get; }
        /// <summary>
        /// 创建实例时传入的效果定义引用。
        /// </summary>
        public GameplayEffectSpec Spec { get; }

        /// <summary>
        /// 已流逝秒数的 Q32.32 定点原始值。
        /// </summary>
        internal long ElapsedRaw
        {
            get => _elapsedRaw;
            set => _elapsedRaw = value;
        }

        /// <summary>
        /// 剩余秒数的 Q32.32 定点原始值，非限时效果保存负一秒的定点表示。
        /// </summary>
        internal long RemainingRaw
        {
            get => _remainingRaw;
            set => _remainingRaw = value;
        }

        /// <summary>
        /// 距下次周期执行的 Q32.32 定点原始值，非周期效果保存负一秒的定点表示。
        /// </summary>
        internal long NextTickRaw
        {
            get => _nextTickRaw;
            set => _nextTickRaw = value;
        }

        /// <summary>
        /// 从定点累计值换算出的已执行秒数；步进时更新。
        /// </summary>
        public float ElapsedSeconds => Fixed64.FromRaw(_elapsedRaw).ToSingle();
        /// <summary>
        /// 从定点值换算出的剩余秒数；非限时效果返回负一，限时效果到期可为负。
        /// </summary>
        public float RemainingSeconds => Fixed64.FromRaw(_remainingRaw).ToSingle();
        /// <summary>
        /// 距下次周期执行的浮点秒数；非周期效果返回负一，周期处理期间可为零或负值。
        /// </summary>
        public float NextTickInSeconds => Fixed64.FromRaw(_nextTickRaw).ToSingle();

        /// <summary>
        /// 实例的层数，创建时为一；容器不会因再次应用同一配置而自动合并实例。
        /// </summary>
        public int StackCount { get; internal set; }

        /// <summary>
        /// 单实例的可变组件状态字典，供组件保存应用时的句柄等后续清理数据。
        /// </summary>
        public Dictionary<object, object> State { get; }

        /// <summary>
        /// 按键读取可赋给指定类型的状态值，空键、缺失或类型不符均返回假。
        /// </summary>
        /// <typeparam name="T">期望的状态值类型。</typeparam>
        /// <param name="key">状态键。</param>
        /// <param name="value">匹配的状态值；失败时为该类型的默认值。</param>
        /// <returns>键存在且状态值匹配指定类型时返回真。</returns>
        public bool TryGetState<T>(object key, out T value)
        {
            if (key != null && State.TryGetValue(key, out var obj) && obj is T t)
            {
                value = t;
                return true;
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 保存状态值，覆盖同一键的旧值；允许值为空，但不允许键为空。
        /// </summary>
        public void SetState(object key, object value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            State[key] = value;
        }

        /// <summary>
        /// 删除指定键的状态；空键或不存在的键返回假。
        /// </summary>
        public bool RemoveState(object key)
        {
            if (key == null) return false;
            return State.Remove(key);
        }

        private long _elapsedRaw;
        private long _remainingRaw;
        private long _nextTickRaw;
    }
}

using System;

namespace AbilityKit.Modifiers
{
    /*
     * 数值来源类型枚举（用于序列化）
     */

    /// <summary>
    /// 数值来源类型枚举
    /// </summary>
    public enum ValueSourceType : byte
    {
        /// <summary>
        /// 固定值
        /// </summary>
        Fixed = 0,

        /// <summary>
        /// 等级曲线
        /// </summary>
        Scalable = 1,

        /// <summary>
        /// 属性引用
        /// </summary>
        Attribute = 2,

        /// <summary>
        /// 时间衰减
        /// </summary>
        TimeDecay = 3,

        /// <summary>
        /// 修饰器管道
        /// </summary>
        Pipeline = 4,
    }

    /*
     * 数值来源接口
     */

    /// <summary>
    /// 数值来源接口。
    /// 定义如何根据上下文计算当前数值。
    ///
    /// 设计原则：
    /// - 单一职责：只负责根据上下文计算数值
    /// - 可组合：通过 IMagnitudeModifier 组合多个变换
    /// - 可序列化：支持 TypeId 用于反序列化
    ///
    /// 使用示例：
    /// ```csharp
    /// // 定义
    /// public interface IValueSource
    /// {
    ///     byte TypeId { get; }
    ///     float Calculate(float level, IModifierContext context);
    /// }
    ///
    /// // 使用
    /// IValueSource source = new TimeDecaySource(50f, 5f);
    /// float value = source.Calculate(1f, context);
    /// ```
    /// </summary>
    public interface IValueSource
    {
        /// <summary>
        /// 类型 ID（用于序列化/反序列化）
        /// </summary>
        byte TypeId { get; }

        /// <summary>
        /// 计算当前数值
        /// </summary>
        /// <param name="level">等级</param>
        /// <param name="context">上下文</param>
        /// <returns>计算后的数值</returns>
        float Calculate(float level, IModifierContext context);

        /// <summary>
        /// 获取基础值（用于缓存估计/比较）
        /// </summary>
        float BaseValue { get; }

        /// <summary>
        /// 是否是时变来源（值会随时间变化）
        /// </summary>
        bool IsTimeVarying { get; }
    }

    /*
     * 固定值来源
     */

    /// <summary>
    /// 固定值来源。
    /// 返回恒定的数值。
    /// </summary>
    public struct FixedValueSource : IValueSource
    {
        /// <summary>
        /// 返回固定值来源的类型编号零。
        /// </summary>
        public byte TypeId => 0;
        /// <summary>
        /// 保存直接返回给调用方的常量。
        /// </summary>
        public float BaseValue { get; private set; }
        /// <summary>
        /// 固定来源不随上下文时间变化。
        /// </summary>
        public bool IsTimeVarying => false;

        /// <summary>
        /// 保存后续计算将返回的固定值。
        /// </summary>
        public FixedValueSource(float value)
        {
            BaseValue = value;
        }

        /// <summary>
        /// 直接返回固定值，不读取等级或上下文。
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public float Calculate(float level, IModifierContext context) => BaseValue;
    }

    /*
     * 等级曲线来源
     */

    /// <summary>
    /// 等级曲线来源。
    /// 根据等级从曲线中插值获取数值。
    /// </summary>
    public struct LevelCurveSource : IValueSource
    {
        /// <summary>
        /// 返回等级曲线来源的类型编号二。
        /// </summary>
        public byte TypeId => 2;
        /// <summary>
        /// 参与曲线缩放的原始基值。
        /// </summary>
        public float BaseValue { get; private set; }
        /// <summary>
        /// 对基值和曲线结果额外施加的倍率。
        /// </summary>
        public float Coefficient { get; private set; }
        /// <summary>
        /// 保留曲线采样数组的引用，按等级和倍率成对存放。
        /// </summary>
        public float[] Curve { get; private set; }
        /// <summary>
        /// 不依赖经过时间，但计算值仍会随输入等级变化。
        /// </summary>
        public bool IsTimeVarying => false;

        /// <summary>
        /// 保存基值、附加倍率和曲线引用，不复制采样数组。
        /// </summary>
        public LevelCurveSource(float baseValue, float coefficient, float[] curve)
        {
            BaseValue = baseValue;
            Coefficient = coefficient;
            Curve = curve;
        }

        /// <summary>
        /// 按传入等级计算曲线倍率，再乘基值和系数；不读取上下文。
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public float Calculate(float level, IModifierContext context)
        {
            float multiplier = MagnitudeModifierUtils.InterpolateCurve(level, Curve);
            return BaseValue * Coefficient * multiplier;
        }
    }

    /*
     * 属性引用来源
     */

    /// <summary>
    /// 属性引用来源。
    /// 获取指定属性的值并乘以系数。
    /// </summary>
    public struct AttributeRefSource : IValueSource
    {
        /// <summary>
        /// 返回属性引用来源的类型编号三。
        /// </summary>
        public byte TypeId => 3;
        /// <summary>
        /// 返回倍率作为基础量值提示，不读取当前属性值。
        /// </summary>
        public float BaseValue => Coefficient;
        /// <summary>
        /// 乘在上下文属性值上的系数。
        /// </summary>
        public float Coefficient { get; private set; }
        /// <summary>
        /// 指定从上下文读出的属性键。
        /// </summary>
        public ModifierKey AttributeKey { get; private set; }
        /// <summary>
        /// 不直接根据经过时间取值，但仍然依赖上下文属性。
        /// </summary>
        public bool IsTimeVarying => false;

        /// <summary>
        /// 指定属性引用和读取后的倍率。
        /// </summary>
        public AttributeRefSource(ModifierKey attributeKey, float coefficient)
        {
            AttributeKey = attributeKey;
            Coefficient = coefficient;
        }

        /// <summary>
        /// 读取指定属性并乘系数；上下文缺失时返回零，忽略等级。
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public float Calculate(float level, IModifierContext context)
        {
            if (context == null) return 0f;
            return context.GetAttribute(AttributeKey) * Coefficient;
        }
    }

    /*
     * 时间衰减来源
     */

    /// <summary>
    /// 时间衰减来源。
    /// 根据已过时间从初始值逐渐衰减到 0。
    /// </summary>
    public struct TimeDecaySource : IValueSource
    {
        /// <summary>
        /// 返回时间衰减来源的类型编号一。
        /// </summary>
        public byte TypeId => 1;
        /// <summary>
        /// 保存衰减开始前尚未乘系数的初始值。
        /// </summary>
        public float BaseValue { get; private set; }
        /// <summary>
        /// 以秒表示衰减时长；非正值不进行衰减。
        /// </summary>
        public float Duration { get; private set; }
        /// <summary>
        /// 指定计算衰减倍率所用的形状。
        /// </summary>
        public DecayType DecayType { get; private set; }
        /// <summary>
        /// 应用于初始值和衰减结果的缩放系数。
        /// </summary>
        public float Coefficient { get; private set; }
        /// <summary>
        /// 自定义衰减曲线的等距采样值数组；保留数组引用。
        /// </summary>
        public float[] Curve { get; private set; }
        /// <summary>
        /// 标记为时变来源，以便调用方处理随时间变化的量值。
        /// </summary>
        public bool IsTimeVarying => true;

        /// <summary>
        /// 以秒设置持续时间，使用指定衰减方式和倍率，不附带采样数组。
        /// </summary>
        public TimeDecaySource(float initialValue, float duration, DecayType decayType = DecayType.Linear, float coefficient = 1f)
        {
            BaseValue = initialValue;
            Duration = duration;
            DecayType = decayType;
            Coefficient = coefficient;
            Curve = null;
        }

        /// <summary>
        /// 使用自定义采样曲线且倍率为一；保留传入数组的引用。
        /// </summary>
        public TimeDecaySource(float initialValue, float duration, float[] curve)
        {
            BaseValue = initialValue;
            Duration = duration;
            DecayType = DecayType.CustomCurve;
            Coefficient = 1f;
            Curve = curve;
        }

        /// <summary>
        /// 按上下文已过秒数求值，到期返回零；缺少上下文或时长非正时返回初始值乘系数。
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public float Calculate(float level, IModifierContext context)
        {
            if (context == null || Duration <= 0f)
                return BaseValue * Coefficient;

            float elapsed = context.ElapsedTime;
            float t = Math.Min(elapsed / Duration, 1f);

            if (t >= 1f) return 0f;

            float decayMultiplier = DecayType == DecayType.CustomCurve
                ? InterpolateCurve(t)
                : MagnitudeModifierUtils.CalculateDecay(t, DecayType);

            return BaseValue * Coefficient * decayMultiplier;
        }

        private float InterpolateCurve(float t)
        {
            if (Curve == null || Curve.Length < 2) return 1f - t;
            if (Curve.Length == 1) return Curve[0];

            int count = Curve.Length;
            int index = (int)(t * (count - 1));
            index = Math.Clamp(index, 0, count - 2);

            float localT = (t * (count - 1)) - index;
            return Curve[index] * (1f - localT) + Curve[index + 1] * localT;
        }
    }

    /*
     * 修饰器管道来源
     */

    /// <summary>
    /// 修饰器管道来源。
    /// 通过修饰器管道计算数值。
    /// </summary>
    public struct PipelineSource : IValueSource
    {
        /// <summary>
        /// 返回管道来源的类型编号四。
        /// </summary>
        public byte TypeId => 4;
        /// <summary>
        /// 保存空管道时使用的回退量值。
        /// </summary>
        public float BaseValue { get; private set; }
        /// <summary>
        /// 保存用于逐步求值的管道数据。
        /// </summary>
        public MagnitudePipelineData PipelineData { get; private set; }
        /// <summary>
        /// 返回构造时指定的时变标记，不扫描管道内容推断。
        /// </summary>
        public bool IsTimeVarying { get; private set; }

        /// <summary>
        /// 保存空管道回退值、管道数据及调用方指定的时变标记。
        /// </summary>
        public PipelineSource(float baseValue, MagnitudePipelineData pipelineData, bool isTimeVarying)
        {
            BaseValue = baseValue;
            PipelineData = pipelineData;
            IsTimeVarying = isTimeVarying;
        }

        /// <summary>
        /// 非空管道从零开始求值；空管道返回基础量值。
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public float Calculate(float level, IModifierContext context)
        {
            if (PipelineData.IsEmpty)
                return BaseValue;

            return PipelineData.Calculate(context, 0f);
        }
    }

    /*
     * 来源注册表
     */

    /// <summary>
    /// 数值来源注册表。
    /// 用于运行时注册自定义来源类型。
    /// </summary>
    public static class ValueSourceRegistry
    {
        private static readonly System.Collections.Generic.Dictionary<byte, Func<IValueSource>> _factories = new();
        private static bool _initialized = false;

        /// <summary>
        /// 注册自定义来源工厂
        /// </summary>
        public static void Register(byte typeId, Func<IValueSource> factory)
        {
            _factories[typeId] = factory;
        }

        /// <summary>
        /// 创建指定类型的来源
        /// </summary>
        public static IValueSource Create(byte typeId)
        {
            if (_factories.TryGetValue(typeId, out var factory))
                return factory();

            return new FixedValueSource(0f);
        }
    }
}

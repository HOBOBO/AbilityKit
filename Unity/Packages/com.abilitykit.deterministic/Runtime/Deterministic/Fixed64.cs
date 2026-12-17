using System;
using System.Globalization;

namespace AbilityKit.Deterministic
{

/// <summary>
/// 有符号 Q32.32 定点数，数值等于原始有符号 64 位整数除以 2^32。
/// </summary>
public readonly struct Fixed64 : IEquatable<Fixed64>, IComparable<Fixed64>, IComparable
{
    private const int FractionalBitsValue = 32;
    private const long OneRawValue = 1L << FractionalBitsValue;

    private const decimal OneDecimal = 4294967296m;

    /// <summary>
    /// 获取定点表示中小数部分的位数，即 32。
    /// </summary>
    public static int FractionalBits => FractionalBitsValue;

    /// <summary>
    /// 获取表示数值一所需的原始整数，即 2^32。
    /// </summary>
    public static long OneRaw => OneRawValue;

    /// <summary>
    /// 获取原始值为零的定点零值，也是默认结构体的值。
    /// </summary>
    public static Fixed64 Zero => new(0);

    /// <summary>
    /// 获取可精确表示的定点常量一。
    /// </summary>
    public static Fixed64 One => new(OneRawValue);

    /// <summary>
    /// 获取可精确表示的定点常量二分之一。
    /// </summary>
    public static Fixed64 Half => new(OneRawValue >> 1);

    /// <summary>
    /// 获取最小可表示值，原始值为最小有符号 64 位整数，数值为负 2^31。
    /// </summary>
    public static Fixed64 MinValue => new(long.MinValue);

    /// <summary>
    /// 获取最大可表示值，比正 2^31 小一个定点最小单位。
    /// </summary>
    public static Fixed64 MaxValue => new(long.MaxValue);

    private Fixed64(long rawValue)
    {
        RawValue = rawValue;
    }

    /// <summary>
    /// 获取未缩放的有符号原始整数；每增加一代表数值增加 2^-32。
    /// </summary>
    public long RawValue { get; }

    /// <summary>
    /// 直接包装 Q32.32 原始整数，不执行缩放或取整。
    /// </summary>
    public static Fixed64 FromRaw(long rawValue) => new(rawValue);

    /// <summary>
    /// 将任意有符号 32 位整数精确转换为定点数。
    /// </summary>
    public static Fixed64 FromInt32(int value) => new(checked((long)value * OneRaw));

    /// <summary>
    /// 将整数精确转换为定点数；超出有符号 32 位整数范围时抛出 OverflowException。
    /// </summary>
    public static Fixed64 FromInt64(long value) => new(checked(value * OneRaw));

    /// <summary>
    /// 将整数比值量化为定点数，缩放后转为原始整数时向零截断。
    /// 分母为零或结果无法表示时抛出异常；备用分支按 decimal 精度计算中间商。
    /// </summary>
    public static Fixed64 FromRatio(long numerator, long denominator)
    {
        if (denominator == 0)
        {
            throw new DivideByZeroException();
        }

        return new(RatioRaw(numerator, denominator));
    }

    /// <summary>
    /// 将十进制数按 2^32 缩放并向零截断为原始整数；缩放或转换溢出时抛出异常。
    /// </summary>
    public static Fixed64 FromDecimal(decimal value) => new(checked((long)(value * OneDecimal)));

    /// <summary>
    /// 将有限的双精度值按 2^32 缩放并向零截断为原始整数。
    /// 拒绝非有限值；缩放后的值超出原始整数范围时抛出 OverflowException。
    /// </summary>
    public static Fixed64 FromDouble(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Floating-point boundary value must be finite.");
        }

        return new(checked((long)(value * OneRaw)));
    }

    /// <summary>
    /// 将单精度值提升为双精度后按相同规则量化；拒绝非有限值和溢出值。
    /// </summary>
    public static Fixed64 FromSingle(float value) => FromDouble(value);

    /// <summary>
    /// 将定点数向零截断为有符号整数，不对负数向下取整。
    /// </summary>
    public long ToInt64() => RawValue / OneRaw;

    /// <summary>
    /// 将定点数向零截断为有符号 32 位整数。
    /// </summary>
    public int ToInt32() => checked((int)ToInt64());

    /// <summary>
    /// 将定点数转换为十进制数；结果受 decimal 精度限制，保留原始值时应使用 RawValue。
    /// </summary>
    public decimal ToDecimal() => RawValue / OneDecimal;

    /// <summary>
    /// 将定点数换算为双精度近似值，不保证能往返还原所有原始位。
    /// </summary>
    public double ToDouble() => RawValue / (double)OneRaw;

    /// <summary>
    /// 经双精度换算后返回单精度近似值，低位可能被舍入。
    /// </summary>
    public float ToSingle() => (float)ToDouble();

    /// <summary>
    /// 按有符号原始值升序比较，与定点数值顺序一致。
    /// </summary>
    public int CompareTo(Fixed64 other) => RawValue.CompareTo(other.RawValue);

    /// <summary>
    /// 比较装箱的定点值；空引用小于当前值，其他类型抛出 ArgumentException。
    /// </summary>
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is Fixed64 other)
        {
            return CompareTo(other);
        }

        throw new ArgumentException($"Object must be of type {nameof(Fixed64)}.", nameof(obj));
    }

    /// <summary>
    /// 仅在两个定点数的原始值相同时返回真。
    /// </summary>
    public bool Equals(Fixed64 other) => RawValue == other.RawValue;

    /// <summary>
    /// 检查对象是否为原始值相同的定点数。
    /// </summary>
    public override bool Equals(object? obj) => obj is Fixed64 other && Equals(other);

    /// <summary>
    /// 使用原始值生成供集合使用的哈希；模拟状态摘要请使用 DeterministicHash。
    /// </summary>
    public override int GetHashCode() => RawValue.GetHashCode();

    /// <summary>
    /// 以固定区域性输出十进制诊断文本；需要无损持久化时保存原始值。
    /// </summary>
    public override string ToString() => ToDecimal().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 相加原始值；结果超出表示范围时抛出 OverflowException。
    /// </summary>
    public static Fixed64 operator +(Fixed64 left, Fixed64 right) => new(checked(left.RawValue + right.RawValue));

    /// <summary>
    /// 从左值减去右值；结果超出表示范围时抛出 OverflowException。
    /// </summary>
    public static Fixed64 operator -(Fixed64 left, Fixed64 right) => new(checked(left.RawValue - right.RawValue));

    /// <summary>
    /// 对原始值取相反数；最小可表示值不可取反，会抛出 OverflowException。
    /// </summary>
    public static Fixed64 operator -(Fixed64 value) => new(checked(-value.RawValue));

    /// <summary>
    /// 对两值相乘并缩回 Q32.32，缩放或转换溢出时抛出异常。
    /// NET7_0_OR_GREATER 分支算术右移，负的非整原始结果向下取整；备用分支用 decimal 计算后向零截断，且中间乘积也可能溢出。
    /// </summary>
    public static Fixed64 operator *(Fixed64 left, Fixed64 right)
    {
        return new(MultiplyRaw(left.RawValue, right.RawValue));
    }

    /// <summary>
    /// 计算定点商并向零截断为原始整数；除数为零或结果溢出时抛出异常。
    /// 两条编译路径分别使用 Int128 和 decimal 计算中间商，不承诺所有输入的末位一致。
    /// </summary>
    public static Fixed64 operator /(Fixed64 left, Fixed64 right)
    {
        if (right.RawValue == 0)
        {
            throw new DivideByZeroException();
        }

        return new(DivideRaw(left.RawValue, right.RawValue));
    }

    /// <summary>
    /// 检查两值的原始整数是否完全相同。
    /// </summary>
    public static bool operator ==(Fixed64 left, Fixed64 right) => left.RawValue == right.RawValue;

    /// <summary>
    /// 检查两值的原始整数是否不同。
    /// </summary>
    public static bool operator !=(Fixed64 left, Fixed64 right) => left.RawValue != right.RawValue;

    /// <summary>
    /// 比较左值是否严格小于右值。
    /// </summary>
    public static bool operator <(Fixed64 left, Fixed64 right) => left.RawValue < right.RawValue;

    /// <summary>
    /// 比较左值是否小于或等于右值。
    /// </summary>
    public static bool operator <=(Fixed64 left, Fixed64 right) => left.RawValue <= right.RawValue;

    /// <summary>
    /// 比较左值是否严格大于右值。
    /// </summary>
    public static bool operator >(Fixed64 left, Fixed64 right) => left.RawValue > right.RawValue;

    /// <summary>
    /// 比较左值是否大于或等于右值。
    /// </summary>
    public static bool operator >=(Fixed64 left, Fixed64 right) => left.RawValue >= right.RawValue;

    /// <summary>
    /// 将有符号 32 位整数无损提升为定点数。
    /// </summary>
    public static implicit operator Fixed64(int value) => FromInt32(value);

    /// <summary>
    /// 丢弃小数部分并向零转换为有符号 32 位整数。
    /// </summary>
    public static explicit operator int(Fixed64 value) => value.ToInt32();

    /// <summary>
    /// 丢弃小数部分并向零转换为有符号 64 位整数。
    /// </summary>
    public static explicit operator long(Fixed64 value) => value.ToInt64();

    /// <summary>
    /// 将定点数转换为受 decimal 表示精度限制的十进制数。
    /// </summary>
    public static explicit operator decimal(Fixed64 value) => value.ToDecimal();

    /// <summary>
    /// 将定点数转换为双精度近似值。
    /// </summary>
    public static explicit operator double(Fixed64 value) => value.ToDouble();

    /// <summary>
    /// 将定点数转换为单精度近似值。
    /// </summary>
    public static explicit operator float(Fixed64 value) => value.ToSingle();

    private static long MultiplyRaw(long leftRaw, long rightRaw)
    {
#if NET7_0_OR_GREATER
        return checked((long)(((Int128)leftRaw * rightRaw) >> FractionalBits));
#else
        return checked((long)(((decimal)leftRaw * rightRaw) / OneDecimal));
#endif
    }

    private static long DivideRaw(long leftRaw, long rightRaw)
    {
#if NET7_0_OR_GREATER
        return checked((long)(((Int128)leftRaw << FractionalBits) / rightRaw));
#else
        return checked((long)(((decimal)leftRaw * OneDecimal) / rightRaw));
#endif
    }

    private static long RatioRaw(long numerator, long denominator)
    {
#if NET7_0_OR_GREATER
        return checked((long)(((Int128)numerator << FractionalBits) / denominator));
#else
        return checked((long)(((decimal)numerator * OneDecimal) / denominator));
#endif
    }
    }
}

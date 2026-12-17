using System;

namespace AbilityKit.Deterministic
{
    /// <summary>
    /// 保存两个 Q32.32 分量的不可变向量；运算沿用定点分量的取整和溢出规则。
    /// </summary>
    public readonly struct FixedVec2 : IEquatable<FixedVec2>
    {
        /// <summary>
        /// 获取两个分量均为零的向量，也是默认值。
        /// </summary>
        public static FixedVec2 Zero => new(Fixed64.Zero, Fixed64.Zero);

        /// <summary>
        /// 获取两个分量均为一的向量，不是单位长度向量。
        /// </summary>
        public static FixedVec2 One => new(Fixed64.One, Fixed64.One);

        /// <summary>
        /// 以指定的横纵分量创建向量，不归一化。
        /// </summary>
        public FixedVec2(Fixed64 x, Fixed64 y)
        {
            X = x;
            Y = y;
        }

        /// <summary>
        /// 获取横轴分量。
        /// </summary>
        public Fixed64 X { get; }

        /// <summary>
        /// 获取纵轴分量。
        /// </summary>
        public Fixed64 Y { get; }

        /// <summary>
        /// 返回向量与自身的定点点积，避免为比较距离平方额外开方。
        /// </summary>
        public Fixed64 SqrMagnitude => Dot(this, this);

        /// <summary>
        /// 对定点平方长度开平方，结果按定点精度舍入。
        /// </summary>
        public Fixed64 Magnitude => DeterministicMath.Sqrt(SqrMagnitude);

        /// <summary>
        /// 将分量分别除以定点长度；计算出的长度为零时返回零向量。
        /// </summary>
        public FixedVec2 Normalized
        {
            get
            {
                var magnitude = Magnitude;
                return magnitude.RawValue == 0 ? Zero : this / magnitude;
            }
        }

        /// <summary>
        /// 返回对应分量乘积之和；中间乘积和加法都受定点范围限制。
        /// </summary>
        public static Fixed64 Dot(FixedVec2 left, FixedVec2 right)
        {
            return (left.X * right.X) + (left.Y * right.Y);
        }

        /// <summary>
        /// 返回二维叉积的标量值，即嵌入三维平面后叉积的纵深分量，可用符号判断转向。
        /// </summary>
        public static Fixed64 Cross(FixedVec2 left, FixedVec2 right)
        {
            return (left.X * right.Y) - (left.Y * right.X);
        }

        /// <summary>
        /// 先计算向量差，再取定点长度；中间差值及平方都可能溢出。
        /// </summary>
        public static Fixed64 Distance(FixedVec2 left, FixedVec2 right)
        {
            return (left - right).Magnitude;
        }

        /// <summary>
        /// 用叉积与点积的 Atan2 求有符号夹角，单位为弧度；两者均为零时返回零。
        /// </summary>
        public static Fixed64 Angle(FixedVec2 from, FixedVec2 to)
        {
            return DeterministicMath.Atan2(Cross(from, to), Dot(from, to));
        }

        /// <summary>
        /// 计算起点加上差向量乘以系数；不钳制系数，允许外推。
        /// </summary>
        public static FixedVec2 Lerp(FixedVec2 from, FixedVec2 to, Fixed64 t)
        {
            return from + ((to - from) * t);
        }

        /// <summary>
        /// 将系数限制在零到一，再进行逐分量插值。
        /// </summary>
        public static FixedVec2 LerpClamped(FixedVec2 from, FixedVec2 to, Fixed64 t)
        {
            return Lerp(from, to, DeterministicMath.Clamp(t, Fixed64.Zero, Fixed64.One));
        }

        /// <summary>
        /// 当两个分量均精确相等时返回真。
        /// </summary>
        public bool Equals(FixedVec2 other) => X == other.X && Y == other.Y;

        /// <summary>
        /// 检查对象是否为分量完全相同的二维定点向量。
        /// </summary>
        public override bool Equals(object? obj) => obj is FixedVec2 other && Equals(other);

        /// <summary>
        /// 生成供本地集合使用的组合哈希；跨运行时状态比较应使用 DeterministicHash。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(X, Y);

        /// <summary>
        /// 以横、纵分量的顺序生成诊断文本。
        /// </summary>
        public override string ToString() => $"({X}, {Y})";

        /// <summary>
        /// 按对应分量相加；任一分量溢出时抛出异常。
        /// </summary>
        public static FixedVec2 operator +(FixedVec2 left, FixedVec2 right)
        {
            return new(left.X + right.X, left.Y + right.Y);
        }

        /// <summary>
        /// 按对应分量用左值减去右值；任一分量溢出时抛出异常。
        /// </summary>
        public static FixedVec2 operator -(FixedVec2 left, FixedVec2 right)
        {
            return new(left.X - right.X, left.Y - right.Y);
        }

        /// <summary>
        /// 对各分量取相反数；定点最小值不可取反。
        /// </summary>
        public static FixedVec2 operator -(FixedVec2 value)
        {
            return new(-value.X, -value.Y);
        }

        /// <summary>
        /// 对各分量乘以同一标量，沿用定点乘法的取整与溢出规则。
        /// </summary>
        public static FixedVec2 operator *(FixedVec2 vector, Fixed64 scalar)
        {
            return new(vector.X * scalar, vector.Y * scalar);
        }

        /// <summary>
        /// 将标量左乘转发到向量右乘，取整与溢出行为相同。
        /// </summary>
        public static FixedVec2 operator *(Fixed64 scalar, FixedVec2 vector) => vector * scalar;

        /// <summary>
        /// 用给定标量逐分量相除，标量为零时抛出 DivideByZeroException。
        /// </summary>
        public static FixedVec2 operator /(FixedVec2 vector, Fixed64 scalar)
        {
            return new(vector.X / scalar, vector.Y / scalar);
        }

        /// <summary>
        /// 判断对应的两个分量是否均相等。
        /// </summary>
        public static bool operator ==(FixedVec2 left, FixedVec2 right) => left.Equals(right);

        /// <summary>
        /// 只要任一对应分量不同就返回真。
        /// </summary>
        public static bool operator !=(FixedVec2 left, FixedVec2 right) => !left.Equals(right);
    }
}

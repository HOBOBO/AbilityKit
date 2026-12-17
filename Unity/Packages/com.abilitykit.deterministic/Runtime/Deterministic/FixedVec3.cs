using System;

namespace AbilityKit.Deterministic
{
    /// <summary>
    /// 保存三个 Q32.32 分量的不可变向量；运算沿用定点分量的取整和溢出规则。
    /// </summary>
    public readonly struct FixedVec3 : IEquatable<FixedVec3>
    {
        /// <summary>
        /// 获取三个分量均为零的向量，也是默认值。
        /// </summary>
        public static FixedVec3 Zero => new(Fixed64.Zero, Fixed64.Zero, Fixed64.Zero);

        /// <summary>
        /// 获取三个分量均为一的向量，不是单位长度向量。
        /// </summary>
        public static FixedVec3 One => new(Fixed64.One, Fixed64.One, Fixed64.One);

        /// <summary>
        /// 保存指定的三个定点坐标，不做单位长度变换。
        /// </summary>
        public FixedVec3(Fixed64 x, Fixed64 y, Fixed64 z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>
        /// 获取 X 轴分量。
        /// </summary>
        public Fixed64 X { get; }

        /// <summary>
        /// 获取 Y 轴分量。
        /// </summary>
        public Fixed64 Y { get; }

        /// <summary>
        /// 获取 Z 轴分量。
        /// </summary>
        public Fixed64 Z { get; }

        /// <summary>
        /// 获取向量与自身的定点点积；中间乘积和累加受定点范围限制。
        /// </summary>
        public Fixed64 SqrMagnitude => Dot(this, this);

        /// <summary>
        /// 对定点平方长度开平方，得到舍入后的定点长度。
        /// </summary>
        public Fixed64 Magnitude => DeterministicMath.Sqrt(SqrMagnitude);

        /// <summary>
        /// 按计算出的长度缩放各分量；长度量化为零时返回零向量。
        /// </summary>
        public FixedVec3 Normalized
        {
            get
            {
                var magnitude = Magnitude;
                return magnitude.RawValue == 0 ? Zero : this / magnitude;
            }
        }

        /// <summary>
        /// 返回三个对应分量的定点乘积之和。
        /// </summary>
        public static Fixed64 Dot(FixedVec3 left, FixedVec3 right)
        {
            return (left.X * right.X) + (left.Y * right.Y) + (left.Z * right.Z);
        }

        /// <summary>
        /// 按右手规则计算左向量与右向量的叉积；调换操作数会改变方向。
        /// </summary>
        public static FixedVec3 Cross(FixedVec3 left, FixedVec3 right)
        {
            return new(
                (left.Y * right.Z) - (left.Z * right.Y),
                (left.Z * right.X) - (left.X * right.Z),
                (left.X * right.Y) - (left.Y * right.X));
        }

        /// <summary>
        /// 计算两向量差的定点长度；中间差值及平方都可能溢出。
        /// </summary>
        public static Fixed64 Distance(FixedVec3 left, FixedVec3 right)
        {
            return (left - right).Magnitude;
        }

        /// <summary>
        /// 返回零到 π 之间的无符号夹角，单位为弧度。
        /// 任一向量的定点平方长度为零时抛出 ArgumentException；余弦在反余弦运算前限制到有效区间。
        /// </summary>
        public static Fixed64 Angle(FixedVec3 from, FixedVec3 to)
        {
            if (from.SqrMagnitude.RawValue == 0 || to.SqrMagnitude.RawValue == 0)
            {
                throw new ArgumentException("Angle is undefined for a zero vector.");
            }

            var cosine = Dot(from, to) / (from.Magnitude * to.Magnitude);
            return DeterministicMath.Acos(DeterministicMath.Clamp(cosine, -Fixed64.One, Fixed64.One));
        }

        /// <summary>
        /// 沿两个向量的差按给定比例插值，不限制比例，可以外推。
        /// </summary>
        public static FixedVec3 Lerp(FixedVec3 from, FixedVec3 to, Fixed64 t)
        {
            return from + ((to - from) * t);
        }

        /// <summary>
        /// 将比例限制在零到一，再进行逐分量插值。
        /// </summary>
        public static FixedVec3 LerpClamped(FixedVec3 from, FixedVec3 to, Fixed64 t)
        {
            return Lerp(from, to, DeterministicMath.Clamp(t, Fixed64.Zero, Fixed64.One));
        }

        /// <summary>
        /// 仅在三个对应分量全部精确相等时返回真。
        /// </summary>
        public bool Equals(FixedVec3 other) => X == other.X && Y == other.Y && Z == other.Z;

        /// <summary>
        /// 检查对象是否为分量完全相同的三维定点向量。
        /// </summary>
        public override bool Equals(object? obj) => obj is FixedVec3 other && Equals(other);

        /// <summary>
        /// 生成供本地集合使用的组合哈希；跨运行时状态比较应使用 DeterministicHash。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        /// <summary>
        /// 以 X、Y、Z 分量顺序生成诊断文本。
        /// </summary>
        public override string ToString() => $"({X}, {Y}, {Z})";

        /// <summary>
        /// 按对应分量相加；任一分量溢出时抛出异常。
        /// </summary>
        public static FixedVec3 operator +(FixedVec3 left, FixedVec3 right)
        {
            return new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);
        }

        /// <summary>
        /// 按对应分量用左值减去右值；任一分量溢出时抛出异常。
        /// </summary>
        public static FixedVec3 operator -(FixedVec3 left, FixedVec3 right)
        {
            return new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
        }

        /// <summary>
        /// 对各分量取相反数；定点最小值不可取反。
        /// </summary>
        public static FixedVec3 operator -(FixedVec3 value)
        {
            return new(-value.X, -value.Y, -value.Z);
        }

        /// <summary>
        /// 对各分量乘以同一标量，沿用定点乘法的取整与溢出规则。
        /// </summary>
        public static FixedVec3 operator *(FixedVec3 vector, Fixed64 scalar)
        {
            return new(vector.X * scalar, vector.Y * scalar, vector.Z * scalar);
        }

        /// <summary>
        /// 将标量左乘转发到向量右乘，取整与溢出行为相同。
        /// </summary>
        public static FixedVec3 operator *(Fixed64 scalar, FixedVec3 vector) => vector * scalar;

        /// <summary>
        /// 用给定标量逐分量相除，标量为零时抛出 DivideByZeroException。
        /// </summary>
        public static FixedVec3 operator /(FixedVec3 vector, Fixed64 scalar)
        {
            return new(vector.X / scalar, vector.Y / scalar, vector.Z / scalar);
        }

        /// <summary>
        /// 判断对应的三个分量是否均相等。
        /// </summary>
        public static bool operator ==(FixedVec3 left, FixedVec3 right) => left.Equals(right);

        /// <summary>
        /// 只要任一对应分量不同就返回真。
        /// </summary>
        public static bool operator !=(FixedVec3 left, FixedVec3 right) => !left.Equals(right);
    }
}

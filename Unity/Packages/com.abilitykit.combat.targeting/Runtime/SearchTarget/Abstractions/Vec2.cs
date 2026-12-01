#nullable enable
using System;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 与具体数学库无关的二维坐标值。
    /// </summary>
    public readonly struct Vec2 : IEquatable<Vec2>
    {
        /// <summary>
        /// 横轴分量，由宿主定义坐标单位。
        /// </summary>
        public float X { get; }
        /// <summary>
        /// 纵轴分量，由宿主定义坐标单位。
        /// </summary>
        public float Y { get; }

        /// <summary>
        /// 以给定分量构造二维值，不检查其有限性。
        /// </summary>
        public Vec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        /// <summary>
        /// 返回两个分量的平方和，单位是坐标单位的平方。
        /// </summary>
        public float SqrMagnitude => X * X + Y * Y;
        /// <summary>
        /// 经框架平方根计算向量长度，单位与分量一致。
        /// </summary>
        public float Magnitude => AbilityKit.Core.Mathematics.MathUtil.Sqrt(SqrMagnitude);

        /// <summary>
        /// 返回逐分量相加的值。
        /// </summary>
        public Vec2 Add(Vec2 other) => this + other;
        /// <summary>
        /// 返回从当前向量逐分量减去另一向量的值。
        /// </summary>
        public Vec2 Subtract(Vec2 other) => this - other;
        /// <summary>
        /// 返回两个分量按同一系数缩放后的值。
        /// </summary>
        public Vec2 Multiply(float scalar) => this * scalar;
        /// <summary>
        /// 返回对应分量乘积之和。
        /// </summary>
        public float Dot(Vec2 other) => X * other.X + Y * other.Y;

        /// <summary>
        /// 使用浮点值的相等语义比较两个分量，不使用误差阈值。
        /// </summary>
        public bool Equals(Vec2 other) => X.Equals(other.X) && Y.Equals(other.Y);
        /// <summary>
        /// 仅当对象是二维值且两个分量分别相等时返回真。
        /// </summary>
        public override bool Equals(object? obj) => obj is Vec2 other && Equals(other);
        /// <summary>
        /// 组合两个分量的哈希值，不用作序列化标识。
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Y.GetHashCode();
            }
        }

        /// <summary>
        /// 按分量值比较相等，不使用误差阈值。
        /// </summary>
        public static bool operator ==(Vec2 left, Vec2 right) => left.Equals(right);
        /// <summary>
        /// 当两个向量的分量值不全相等时返回真。
        /// </summary>
        public static bool operator !=(Vec2 left, Vec2 right) => !left.Equals(right);
        /// <summary>
        /// 返回两个向量的逐分量和。
        /// </summary>
        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        /// <summary>
        /// 返回左操作数减去右操作数的逐分量差。
        /// </summary>
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        /// <summary>
        /// 返回用右侧系数缩放左侧向量的结果。
        /// </summary>
        public static Vec2 operator *(Vec2 a, float s) => new Vec2(a.X * s, a.Y * s);
        /// <summary>
        /// 返回用左侧系数缩放右侧向量的结果。
        /// </summary>
        public static Vec2 operator *(float s, Vec2 a) => new Vec2(a.X * s, a.Y * s);

        /// <summary>
        /// 两个分量均为零的向量。
        /// </summary>
        public static readonly Vec2 Zero = new Vec2(0, 0);
        /// <summary>
        /// 沿正纵轴的单位向量。
        /// </summary>
        public static readonly Vec2 Up = new Vec2(0, 1);
    }
}

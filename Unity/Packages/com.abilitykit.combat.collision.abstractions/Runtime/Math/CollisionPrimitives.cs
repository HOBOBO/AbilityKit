using System;

namespace AbilityKit.Core.Mathematics
{
    /// <summary>
    /// 球体碰撞形状
    /// </summary>
    public readonly struct Sphere : IEquatable<Sphere>
    {
        /// <summary>
        /// 球心，坐标空间由使用方决定。
        /// </summary>
        public readonly Vec3 Center;
        /// <summary>
        /// 从球心到球面的非负距离。
        /// </summary>
        public readonly float Radius;

        /// <summary>
        /// 按给定球心构造球体，负半径按零处理。
        /// </summary>
        public Sphere(in Vec3 center, float radius)
        {
            Center = center;
            Radius = MathUtil.Max(0f, radius);
        }

        /// <summary>
        /// 比较两个球体的球心和半径。
        /// </summary>
        public bool Equals(Sphere other) => Center.Equals(other.Center) && Radius.Equals(other.Radius);
        /// <summary>
        /// 判断对象是否为具有相同球心和半径的球体。
        /// </summary>
        public override bool Equals(object obj) => obj is Sphere other && Equals(other);
        /// <summary>
        /// 根据球心和半径计算哈希值。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(Center, Radius);
    }

    /// <summary>
    /// 轴对齐包围盒
    /// </summary>
    public readonly struct Aabb : IEquatable<Aabb>
    {
        /// <summary>
        /// 各坐标轴上的最小角点。
        /// </summary>
        public readonly Vec3 Min;
        /// <summary>
        /// 各坐标轴上的最大角点。
        /// </summary>
        public readonly Vec3 Max;

        /// <summary>
        /// 按给定角点构造包围盒，不自动交换颠倒的边界。
        /// </summary>
        public Aabb(in Vec3 min, in Vec3 max)
        {
            Min = min;
            Max = max;
        }

        /// <summary>
        /// 两个边界角点的中点。
        /// </summary>
        public Vec3 Center => (Min + Max) * 0.5f;
        /// <summary>
        /// 各坐标轴的完整边长，不是半尺寸。
        /// </summary>
        public Vec3 Extents => Max - Min;

        /// <summary>
        /// 计算盒体表面积，计算时将负边长按零处理。
        /// </summary>
        public float SurfaceArea()
        {
            var e = Extents;
            var ex = MathUtil.Max(0f, e.X);
            var ey = MathUtil.Max(0f, e.Y);
            var ez = MathUtil.Max(0f, e.Z);
            return 2f * (ex * ey + ey * ez + ez * ex);
        }

        /// <summary>
        /// 判断点是否位于盒内或恰好落在边界上。
        /// </summary>
        public bool Contains(in Vec3 point)
        {
            return point.X >= Min.X && point.X <= Max.X
                && point.Y >= Min.Y && point.Y <= Max.Y
                && point.Z >= Min.Z && point.Z <= Max.Z;
        }

        /// <summary>
        /// 判断两个盒体是否重叠；仅在边、角或面上接触也算相交。
        /// </summary>
        public bool Intersects(in Aabb other)
        {
            return Min.X <= other.Max.X && Max.X >= other.Min.X
                && Min.Y <= other.Max.Y && Max.Y >= other.Min.Y
                && Min.Z <= other.Max.Z && Max.Z >= other.Min.Z;
        }

        /// <summary>
        /// 返回各面向外移动指定距离的盒体；负值收缩，不校验收缩后的边界顺序。
        /// </summary>
        public Aabb Expand(float amount)
        {
            var v = new Vec3(amount, amount, amount);
            return new Aabb(Min - v, Max + v);
        }

        /// <summary>
        /// 比较两个包围盒的最小与最大角点。
        /// </summary>
        public bool Equals(Aabb other) => Min.Equals(other.Min) && Max.Equals(other.Max);
        /// <summary>
        /// 判断对象是否为具有相同边界的轴对齐包围盒。
        /// </summary>
        public override bool Equals(object obj) => obj is Aabb other && Equals(other);
        /// <summary>
        /// 根据两个边界角点计算哈希值。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(Min, Max);
    }

    /// <summary>
    /// 胶囊体（用于角色碰撞体）
    /// </summary>
    public readonly struct Capsule : IEquatable<Capsule>
    {
        /// <summary>
        /// 胶囊轴线的第一个端点，即一个半球的球心。
        /// </summary>
        public readonly Vec3 A;
        /// <summary>
        /// 胶囊轴线的第二个端点，即另一个半球的球心。
        /// </summary>
        public readonly Vec3 B;
        /// <summary>
        /// 轴线到胶囊表面的非负距离。
        /// </summary>
        public readonly float Radius;

        /// <summary>
        /// 按有序的轴线端点和半径构造胶囊，负半径按零处理。
        /// </summary>
        public Capsule(in Vec3 a, in Vec3 b, float radius)
        {
            A = a;
            B = b;
            Radius = MathUtil.Max(0f, radius);
        }

        /// <summary>
        /// 胶囊轴线的中点。
        /// </summary>
        public Vec3 Center => (A + B) * 0.5f;

        /// <summary>
        /// 按端点顺序比较两个胶囊的轴线和半径；交换端点不保证相等。
        /// </summary>
        public bool Equals(Capsule other) => A.Equals(other.A) && B.Equals(other.B) && Radius.Equals(other.Radius);
        /// <summary>
        /// 判断对象是否为端点顺序和半径均相同的胶囊。
        /// </summary>
        public override bool Equals(object obj) => obj is Capsule other && Equals(other);
        /// <summary>
        /// 根据有序端点和半径计算哈希值。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(A, B, Radius);
    }

    /// <summary>
    /// 有向包围盒（OBB）
    /// </summary>
    public readonly struct Obb : IEquatable<Obb>
    {
        /// <summary>
        /// 有向盒的中心，不是盒角。
        /// </summary>
        public readonly Vec3 Center;
        /// <summary>
        /// 从盒的局部轴转到当前坐标空间的旋转。
        /// </summary>
        public readonly Quat Rotation;
        /// <summary>
        /// 沿盒体局部右、上、前轴的半尺寸。
        /// </summary>
        public readonly Vec3 HalfExtents;

        /// <summary>
        /// 构造有向盒，按原值保存旋转，负的半尺寸分量按零处理。
        /// </summary>
        public Obb(in Vec3 center, in Quat rotation, in Vec3 halfExtents)
        {
            Center = center;
            Rotation = rotation;
            HalfExtents = new Vec3(
                MathUtil.Max(0f, halfExtents.X),
                MathUtil.Max(0f, halfExtents.Y),
                MathUtil.Max(0f, halfExtents.Z));
        }

        /// <summary>
        /// 局部右轴在当前坐标空间中的方向。
        /// </summary>
        public Vec3 Right => Rotation.Rotate(Vec3.Right);
        /// <summary>
        /// 局部上轴在当前坐标空间中的方向。
        /// </summary>
        public Vec3 Up => Rotation.Rotate(Vec3.Up);
        /// <summary>
        /// 局部前轴在当前坐标空间中的方向。
        /// </summary>
        public Vec3 Forward => Rotation.Rotate(Vec3.Forward);

        /// <summary>
        /// 变换到世界空间（仅平移旋转，不缩放）
        /// </summary>
        public Obb Transform(in Transform3 t)
        {
            return new Obb(t.TransformPoint(Center), t.Rotation * Rotation, HalfExtents);
        }

        /// <summary>
        /// 获取局部轴
        /// </summary>
        public void GetAxes(out Vec3 right, out Vec3 up, out Vec3 forward)
        {
            right = Right;
            up = Up;
            forward = Forward;
        }

        /// <summary>
        /// 获取 8 个角点
        /// </summary>
        public void GetCorners(out Vec3 c0, out Vec3 c1, out Vec3 c2, out Vec3 c3,
            out Vec3 c4, out Vec3 c5, out Vec3 c6, out Vec3 c7)
        {
            var r = Right * HalfExtents.X;
            var u = Up * HalfExtents.Y;
            var f = Forward * HalfExtents.Z;
            c0 = Center - r - u - f;
            c1 = Center - r - u + f;
            c2 = Center - r + u - f;
            c3 = Center - r + u + f;
            c4 = Center + r - u - f;
            c5 = Center + r - u + f;
            c6 = Center + r + u - f;
            c7 = Center + r + u + f;
        }

        /// <summary>
        /// 比较中心、旋转及半尺寸的存储值，不判断几何体是否等价。
        /// </summary>
        public bool Equals(Obb other) => Center.Equals(other.Center) && Rotation.Equals(other.Rotation) && HalfExtents.Equals(other.HalfExtents);
        /// <summary>
        /// 判断对象是否为具有相同中心、旋转及半尺寸的有向盒。
        /// </summary>
        public override bool Equals(object obj) => obj is Obb other && Equals(other);
        /// <summary>
        /// 根据中心、旋转及半尺寸计算哈希值。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(Center, Rotation, HalfExtents);
    }

    /// <summary>
    /// 碰撞体形状类型
    /// </summary>
    public enum ColliderShapeType
    {
        /// <summary>
        /// 用球心和半径描述的球体。
        /// </summary>
        Sphere = 1,
        /// <summary>
        /// 用最小和最大角点描述的轴对齐盒。
        /// </summary>
        Aabb = 2,
        /// <summary>
        /// 用轴线端点和半径描述的胶囊。
        /// </summary>
        Capsule = 3,
        /// <summary>
        /// 用中心、旋转和半尺寸描述的有向盒。
        /// </summary>
        OBB = 4
    }

    /// <summary>
    /// 碰撞体形状（联合体）
    /// </summary>
    public readonly struct ColliderShape : IEquatable<ColliderShape>
    {
        /// <summary>
        /// 标记当前有效的形状字段；默认结构值没有有效的形状类型。
        /// </summary>
        public readonly ColliderShapeType Type;
        /// <summary>
        /// 球体数据，仅在类型为球体时有效。
        /// </summary>
        public readonly Sphere Sphere;
        /// <summary>
        /// 轴对齐盒数据，仅在类型为轴对齐盒时有效。
        /// </summary>
        public readonly Aabb Aabb;
        /// <summary>
        /// 胶囊数据，仅在类型为胶囊时有效。
        /// </summary>
        public readonly Capsule Capsule;
        /// <summary>
        /// 有向盒数据，仅在类型为有向盒时有效。
        /// </summary>
        public readonly Obb Obb;

        private ColliderShape(ColliderShapeType type, in Sphere sphere, in Aabb aabb, in Capsule capsule, in Obb obb)
        {
            Type = type;
            Sphere = sphere;
            Aabb = aabb;
            Capsule = capsule;
            Obb = obb;
        }

        /// <summary>
        /// 由球心和半径创建球体形状，负半径按零处理。
        /// </summary>
        public static ColliderShape CreateSphere(in Vec3 center, float radius) => new ColliderShape(ColliderShapeType.Sphere, new Sphere(center, radius), default, default, default);
        /// <summary>
        /// 将已有球体值封装成带类型标记的碰撞形状。
        /// </summary>
        public static ColliderShape CreateSphere(in Sphere sphere) => new ColliderShape(ColliderShapeType.Sphere, sphere, default, default, default);
        /// <summary>
        /// 由最小与最大角点创建轴对齐盒，不重新排序边界。
        /// </summary>
        public static ColliderShape CreateAabb(in Vec3 min, in Vec3 max) => new ColliderShape(ColliderShapeType.Aabb, default, new Aabb(min, max), default, default);
        /// <summary>
        /// 由轴线端点及半径创建胶囊形状，负半径按零处理。
        /// </summary>
        public static ColliderShape CreateCapsule(in Vec3 a, in Vec3 b, float radius) => new ColliderShape(ColliderShapeType.Capsule, default, default, new Capsule(a, b, radius), default);
        /// <summary>
        /// 由中心、旋转及局部半尺寸创建有向盒形状。
        /// </summary>
        public static ColliderShape CreateObb(in Vec3 center, in Quat rotation, in Vec3 halfExtents) => new ColliderShape(ColliderShapeType.OBB, default, default, default, new Obb(center, rotation, halfExtents));

        /// <summary>
        /// 比较形状类型及各载荷的存储值，不执行几何等价判断。
        /// </summary>
        public bool Equals(ColliderShape other) => Type == other.Type && Sphere.Equals(other.Sphere) && Aabb.Equals(other.Aabb) && Capsule.Equals(other.Capsule) && Obb.Equals(other.Obb);
        /// <summary>
        /// 判断对象是否为具有相同类型和载荷的碰撞形状。
        /// </summary>
        public override bool Equals(object obj) => obj is ColliderShape other && Equals(other);
        /// <summary>
        /// 根据形状类型及各载荷计算哈希值。
        /// </summary>
        public override int GetHashCode() => HashCode.Combine(Type, Sphere, Aabb, Capsule, Obb);
    }

    /// <summary>
    /// 碰撞响应类型
    /// </summary>
    public enum CollisionResponse
    {
        /// <summary>
        /// 层对不参与碰撞检测。
        /// </summary>
        Ignore = 0,
        /// <summary>
        /// 层对参与检测，并可被查询方作为阻挡处理。
        /// </summary>
        Block = 1,
        /// <summary>
        /// 层对参与检测，但层关系本身不要求阻挡。
        /// </summary>
        Overlap = 2
    }

    /// <summary>
    /// 碰撞层常量
    /// </summary>
    public static class CollisionLayers
    {
        /// <summary>
        /// 未归入专用类别的默认碰撞层。
        /// </summary>
        public const int Default = 0;
        /// <summary>
        /// 玩家对象使用的约定碰撞层。
        /// </summary>
        public const int Player = 1;
        /// <summary>
        /// 怪物对象使用的约定碰撞层。
        /// </summary>
        public const int Monster = 2;
        /// <summary>
        /// 投射物使用的约定碰撞层。
        /// </summary>
        public const int Projectile = 3;
        /// <summary>
        /// 建筑物使用的约定碰撞层。
        /// </summary>
        public const int Building = 4;
        /// <summary>
        /// 地形使用的约定碰撞层。
        /// </summary>
        public const int Terrain = 5;
        /// <summary>
        /// 可破坏物使用的约定碰撞层。
        /// </summary>
        public const int Destructible = 6;
        /// <summary>
        /// 物品使用的约定碰撞层。
        /// </summary>
        public const int Item = 7;
        /// <summary>
        /// 已命名的内置层数量，不限制自定义层。
        /// </summary>
        public const int Count = 8;
        /// <summary>
        /// 碰撞层矩阵支持的层数量，不代表位掩码的位数。
        /// </summary>
        public const int MaxLayers = 64;
    }
}

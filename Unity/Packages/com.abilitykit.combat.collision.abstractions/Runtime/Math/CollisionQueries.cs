using System;
using AbilityKit.Deterministic;

namespace AbilityKit.Core.Mathematics
{
    /// <summary>
    /// 提供同一坐标空间内的几何相交与距离计算，不处理碰撞层或世界注册。
    /// </summary>
    public static class CollisionQueries
    {
        /// <summary>
        /// 求射线与球面的首个非负交点；从球内出发时取出点。
        /// </summary>
        /// <returns>射线正向存在交点时返回真。</returns>
        public static bool Raycast(in Ray3 ray, in Sphere sphere, out float distance, out Vec3 normal)
        {
            /*
             * 用定点运算求解射线与球面的二次方程，判别式开方和法线归一化也沿用定点内核。
             */
            var o = DeterministicMathBridge.ToFixed(ray.Origin);
            var d = DeterministicMathBridge.ToFixed(ray.Direction);
            var c = DeterministicMathBridge.ToFixed(sphere.Center);
            var r = Fixed64.FromSingle(sphere.Radius);

            var oc = o - c;
            var a = FixedVec3.Dot(d, d);
            var b = Fixed64.FromInt64(2) * FixedVec3.Dot(oc, d);
            var cc = FixedVec3.Dot(oc, oc) - r * r;
            var discriminant = (b * b) - (Fixed64.FromInt64(4) * a * cc);

            if (discriminant < Fixed64.Zero)
            {
                distance = 0f;
                normal = Vec3.Zero;
                return false;
            }

            var sqrt = DeterministicMath.Sqrt(discriminant);
            var inv2a = Fixed64.FromInt64(2) * a;
            var t0 = (-b - sqrt) / inv2a;
            var t1 = (-b + sqrt) / inv2a;

            var t = t0;
            if (t < Fixed64.Zero) t = t1;
            if (t < Fixed64.Zero)
            {
                distance = 0f;
                normal = Vec3.Zero;
                return false;
            }

            distance = t.ToSingle();
            var hitDelta = (o + (d * t)) - c;
            var len = DeterministicMath.Sqrt(hitDelta.SqrMagnitude);
            normal = len > DeterministicMathBridge.Epsilon
                ? DeterministicMathBridge.ToVec3(hitDelta / len)
                : Vec3.Zero;
            return true;
        }

        /// <summary>
        /// 用三个轴的区间裁剪射线；从盒内开始时距离取出点，法线仍由进入区间决定。
        /// </summary>
        public static bool Raycast(in Ray3 ray, in Aabb aabb, out float distance, out Vec3 normal)
        {
            var tmin = float.NegativeInfinity;
            var tmax = float.PositiveInfinity;
            normal = Vec3.Zero;

            if (!Slab(ray.Origin.X, ray.Direction.X, aabb.Min.X, aabb.Max.X, ref tmin, ref tmax, new Vec3(-1f, 0f, 0f), new Vec3(1f, 0f, 0f), ref normal))
            {
                distance = 0f;
                return false;
            }

            if (!Slab(ray.Origin.Y, ray.Direction.Y, aabb.Min.Y, aabb.Max.Y, ref tmin, ref tmax, new Vec3(0f, -1f, 0f), new Vec3(0f, 1f, 0f), ref normal))
            {
                distance = 0f;
                return false;
            }

            if (!Slab(ray.Origin.Z, ray.Direction.Z, aabb.Min.Z, aabb.Max.Z, ref tmin, ref tmax, new Vec3(0f, 0f, -1f), new Vec3(0f, 0f, 1f), ref normal))
            {
                distance = 0f;
                return false;
            }

            if (tmax < 0f)
            {
                distance = 0f;
                return false;
            }

            distance = tmin >= 0f ? tmin : tmax;
            return true;
        }

        private static bool Slab(float origin, float direction, float min, float max, ref float tmin, ref float tmax, in Vec3 nMin, in Vec3 nMax, ref Vec3 normal)
        {
            if (MathUtil.Abs(direction) < MathUtil.Epsilon)
            {
                return origin >= min && origin <= max;
            }

            var invD = 1f / direction;
            var t1 = (min - origin) * invD;
            var t2 = (max - origin) * invD;
            var n1 = nMin;
            var n2 = nMax;

            if (t1 > t2)
            {
                (t1, t2) = (t2, t1);
                (n1, n2) = (n2, n1);
            }

            if (t1 > tmin)
            {
                tmin = t1;
                normal = n1;
            }

            if (t2 < tmax) tmax = t2;

            return tmin <= tmax;
        }

        /// <summary>
        /// 判断球心距离是否不大于两球半径之和，外切也算重叠。
        /// </summary>
        public static bool Overlap(in Sphere a, in Sphere b)
        {
            var r = a.Radius + b.Radius;
            return (a.Center - b.Center).SqrMagnitude <= r * r;
        }

        /// <summary>
        /// 根据球心到盒内最近点的距离判断重叠，接触边界也算命中。
        /// </summary>
        public static bool Overlap(in Sphere sphere, in Aabb aabb)
        {
            var cx = MathUtil.Clamp(sphere.Center.X, aabb.Min.X, aabb.Max.X);
            var cy = MathUtil.Clamp(sphere.Center.Y, aabb.Min.Y, aabb.Max.Y);
            var cz = MathUtil.Clamp(sphere.Center.Z, aabb.Min.Z, aabb.Max.Z);
            var d = new Vec3(cx, cy, cz) - sphere.Center;
            return d.SqrMagnitude <= sphere.Radius * sphere.Radius;
        }

        /// <summary>
        /// 判断两个轴对齐盒在三个轴上的闭区间是否都重叠。
        /// </summary>
        public static bool Overlap(in Aabb a, in Aabb b)
        {
            return a.Min.X <= b.Max.X && a.Max.X >= b.Min.X &&
                   a.Min.Y <= b.Max.Y && a.Max.Y >= b.Min.Y &&
                   a.Min.Z <= b.Max.Z && a.Max.Z >= b.Min.Z;
        }

        /// <summary>
        /// 计算点到闭线段的最短距离平方。
        /// </summary>
        /// <param name="p">待测点。</param>
        /// <param name="a">线段起点。</param>
        /// <param name="b">线段终点。</param>
        /// <param name="t">最近点在起点至终点之间的归一化位置；退化线段返回零。</param>
        /// <returns>待测点到最近点的距离平方。</returns>
        public static float DistancePointSegmentSquared(in Vec3 p, in Vec3 a, in Vec3 b, out float t)
        {
            var ab = b - a;
            var ap = p - a;
            var abLenSq = ab.SqrMagnitude;

            if (abLenSq <= MathUtil.Epsilon)
            {
                t = 0f;
                return (p - a).SqrMagnitude;
            }

            t = Vec3.Dot(ap, ab) / abLenSq;
            t = MathUtil.Clamp01(t);
            var closest = a + ab * t;
            return (p - closest).SqrMagnitude;
        }

        /// <summary>
        /// 根据球心到胶囊轴线的最近距离与两个半径之和判断重叠。
        /// </summary>
        public static bool Overlap(in Sphere sphere, in Capsule capsule)
        {
            _ = DistancePointSegmentSquared(sphere.Center, capsule.A, capsule.B, out _);
            var distSq = DistancePointSegmentSquared(sphere.Center, capsule.A, capsule.B, out _);
            var r = sphere.Radius + capsule.Radius;
            return distSq <= r * r;
        }

        /// <summary>
        /// 近似检测射线与胶囊的相交；只命中外包盒而未命中端球时，可能返回零法线的近似命中。
        /// </summary>
        public static bool Raycast(in Ray3 ray, in Capsule capsule, out float distance, out Vec3 normal)
        {
            /*
             * 胶囊射线检测用轴线两端的球体和整体外包盒近似，不对中段圆柱求精确交点。
             */
            var min = Vec3.Min(capsule.A, capsule.B) - new Vec3(capsule.Radius, capsule.Radius, capsule.Radius);
            var max = Vec3.Max(capsule.A, capsule.B) + new Vec3(capsule.Radius, capsule.Radius, capsule.Radius);
            if (!Raycast(ray, new Aabb(min, max), out var dAabb, out _))
            {
                distance = 0f;
                normal = Vec3.Zero;
                return false;
            }

            var hit = false;
            var bestD = float.PositiveInfinity;
            var bestN = Vec3.Zero;

            if (Raycast(ray, new Sphere(capsule.A, capsule.Radius), out var d0, out var n0) && d0 < bestD)
            {
                hit = true;
                bestD = d0;
                bestN = n0;
            }

            if (Raycast(ray, new Sphere(capsule.B, capsule.Radius), out var d1, out var n1) && d1 < bestD)
            {
                hit = true;
                bestD = d1;
                bestN = n1;
            }

            if (!hit)
            {
                /*
                 * 仅命中外包盒时保留近似距离，用零法线表示没有求得胶囊表面法线。
                 */
                hit = true;
                bestD = dAabb;
                bestN = Vec3.Zero;
            }

            distance = bestD;
            normal = bestN;
            return true;
        }

        /// <summary>
        /// 按带标记的形状类型选择射线算法；未知类型返回未命中，胶囊沿用近似算法。
        /// </summary>
        public static bool Raycast(in Ray3 ray, in ColliderShape shape, out float distance, out Vec3 normal)
        {
            switch (shape.Type)
            {
                case ColliderShapeType.Sphere:
                    return Raycast(ray, shape.Sphere, out distance, out normal);
                case ColliderShapeType.Aabb:
                    return Raycast(ray, shape.Aabb, out distance, out normal);
                case ColliderShapeType.Capsule:
                    return Raycast(ray, shape.Capsule, out distance, out normal);
                case ColliderShapeType.OBB:
                    return Raycast(ray, shape.Obb, out distance, out normal);
                default:
                    distance = 0f;
                    normal = Vec3.Zero;
                    return false;
            }
        }

        /// <summary>
        /// 按形状类型判断与球的重叠；未知或默认形状不命中。
        /// </summary>
        public static bool Overlap(in Sphere sphere, in ColliderShape shape)
        {
            switch (shape.Type)
            {
                case ColliderShapeType.Sphere:
                    return Overlap(sphere, shape.Sphere);
                case ColliderShapeType.Aabb:
                    return Overlap(sphere, shape.Aabb);
                case ColliderShapeType.Capsule:
                    return Overlap(sphere, shape.Capsule);
                case ColliderShapeType.OBB:
                    return OverlapObbSphere(in shape.Obb, in sphere);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 将射线投影到有向盒局部轴上裁剪，输出交点距离和存于原坐标空间的法线。
        /// </summary>
        public static bool Raycast(in Ray3 ray, in Obb obb, out float distance, out Vec3 normal)
        {
            obb.GetAxes(out var right, out var up, out var forward);
            var e = obb.HalfExtents;

            var obbToRay = ray.Origin - obb.Center;

            /*
             * 将射线的相对起点和方向投影到盒体局部轴，裁剪时用原空间的轴记录法线。
             */
            var f0 = right;
            var f1 = up;
            var f2 = forward;

            var ox = Vec3.Dot(obbToRay, f0);
            var oy = Vec3.Dot(obbToRay, f1);
            var oz = Vec3.Dot(obbToRay, f2);

            var dx = Vec3.Dot(ray.Direction, f0);
            var dy = Vec3.Dot(ray.Direction, f1);
            var dz = Vec3.Dot(ray.Direction, f2);

            var ex = e.X;
            var ey = e.Y;
            var ez = e.Z;

            var tmin = float.NegativeInfinity;
            var tmax = float.PositiveInfinity;
            normal = Vec3.Zero;

            if (!Slab(ox, dx, -ex, ex, ref tmin, ref tmax, -f0, f0, ref normal)) { distance = 0f; return false; }
            if (!Slab(oy, dy, -ey, ey, ref tmin, ref tmax, -f1, f1, ref normal)) { distance = 0f; return false; }
            if (!Slab(oz, dz, -ez, ez, ref tmin, ref tmax, -f2, f2, ref normal)) { distance = 0f; return false; }

            if (tmax < 0f) { distance = 0f; return false; }

            distance = tmin >= 0f ? tmin : tmax;
            return true;
        }

        /// <summary>
        /// 将胶囊近似为轴线中点处的球来检测盒体重叠；不检测整条胶囊轴线。
        /// </summary>
        public static bool Overlap(in Aabb a, in Capsule capsule)
        {
            var closest = new Vec3(
                MathUtil.Clamp(capsule.Center.X, a.Min.X, a.Max.X),
                MathUtil.Clamp(capsule.Center.Y, a.Min.Y, a.Max.Y),
                MathUtil.Clamp(capsule.Center.Z, a.Min.Z, a.Max.Z));

            var distSq = (closest - capsule.Center).SqrMagnitude;
            return distSq <= capsule.Radius * capsule.Radius;
        }

        /// <summary>
        /// 将第一个胶囊近似为以其中点为球心的球，对第二个胶囊轴线测距；交换参数可能改变结果。
        /// </summary>
        public static bool Overlap(in Capsule a, in Capsule b)
        {
            var distSq = DistancePointSegmentSquared(a.Center, b.A, b.B, out _);
            var r = a.Radius + b.Radius;
            return distSq <= r * r;
        }

        private static bool OverlapObbSphere(in Obb obb, in Sphere sphere)
        {
            obb.GetAxes(out var right, out var up, out var forward);
            var e = obb.HalfExtents;

            var d = sphere.Center - obb.Center;

            var qx = Vec3.Dot(d, right);
            var qy = Vec3.Dot(d, up);
            var qz = Vec3.Dot(d, forward);

            var ex = e.X;
            var ey = e.Y;
            var ez = e.Z;

            var cx = qx;
            if (cx < -ex) cx = -ex;
            if (cx > ex) cx = ex;

            var cy = qy;
            if (cy < -ey) cy = -ey;
            if (cy > ey) cy = ey;

            var cz = qz;
            if (cz < -ez) cz = -ez;
            if (cz > ez) cz = ez;

            var dx = qx - cx;
            var dy = qy - cy;
            var dz = qz - cz;
            return dx * dx + dy * dy + dz * dz <= sphere.Radius * sphere.Radius;
        }

        /// <summary>
        /// 检查两个有向盒在各自局部轴及轴对叉积上的分离状态，边界接触算重叠。
        /// </summary>
        public static bool Overlap(in Obb a, in Obb b)
        {
            a.GetAxes(out var ar0, out var ar1, out var ar2);
            b.GetAxes(out var br0, out var br1, out var br2);

            var ae = a.HalfExtents;
            var be = b.HalfExtents;

            var d = b.Center - a.Center;

            var ad = new[] { Vec3.Dot(d, ar0), Vec3.Dot(d, ar1), Vec3.Dot(d, ar2) };
            var bd = new[] { Vec3.Dot(d, br0), Vec3.Dot(d, br1), Vec3.Dot(d, br2) };
            var r = new[] { ae.X, ae.Y, ae.Z };
            var s = new[] { be.X, be.Y, be.Z };

            var ra = r[0];
            var rb = s[0] * MathUtil.Abs(Vec3.Dot(ar0, br0)) + s[1] * MathUtil.Abs(Vec3.Dot(ar0, br1)) + s[2] * MathUtil.Abs(Vec3.Dot(ar0, br2));
            if (MathUtil.Abs(ad[0]) > ra + rb) return false;

            ra = r[1];
            rb = s[0] * MathUtil.Abs(Vec3.Dot(ar1, br0)) + s[1] * MathUtil.Abs(Vec3.Dot(ar1, br1)) + s[2] * MathUtil.Abs(Vec3.Dot(ar1, br2));
            if (MathUtil.Abs(ad[1]) > ra + rb) return false;

            ra = r[2];
            rb = s[0] * MathUtil.Abs(Vec3.Dot(ar2, br0)) + s[1] * MathUtil.Abs(Vec3.Dot(ar2, br1)) + s[2] * MathUtil.Abs(Vec3.Dot(ar2, br2));
            if (MathUtil.Abs(ad[2]) > ra + rb) return false;

            return true;
        }
    }
}

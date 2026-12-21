using System;
using System.Collections.Generic;
using AbilityKit.Combat.Collision;

namespace AbilityKit.Core.Mathematics
{
    /// <summary>
    /// 碰撞世界分配的本地句柄；不代表业务实体身份，不能跨世界使用。
    /// </summary>
    public readonly struct ColliderId : IEquatable<ColliderId>
    {
        /// <summary>
        /// 句柄的原始整数值；内置世界从一开始分配。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装原始句柄值，不检查它是否属于某个世界。
        /// </summary>
        public ColliderId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 比较句柄整数值，不验证关联碰撞体是否存活。
        /// </summary>
        public bool Equals(ColliderId other) => Value == other.Value;
        /// <summary>
        /// 判断对象是否为具有相同整数值的碰撞句柄。
        /// </summary>
        public override bool Equals(object obj) => obj is ColliderId other && Equals(other);
        /// <summary>
        /// 使用句柄整数值作为哈希值。
        /// </summary>
        public override int GetHashCode() => Value;
        /// <summary>
        /// 返回句柄整数值的文本表示。
        /// </summary>
        public override string ToString() => Value.ToString();

        /// <summary>
        /// 表示未分配句柄的默认值。
        /// </summary>
        public static ColliderId Invalid => default;
        /// <summary>
        /// 判断两个句柄的整数值是否相同。
        /// </summary>
        public static bool operator ==(ColliderId lhs, ColliderId rhs) => lhs.Value == rhs.Value;
        /// <summary>
        /// 判断两个句柄的整数值是否不同。
        /// </summary>
        public static bool operator !=(ColliderId lhs, ColliderId rhs) => lhs.Value != rhs.Value;
    }

    /// <summary>
    /// 射线或形状扫掠命中的碰撞体与世界空间查询结果。
    /// </summary>
    public readonly struct RaycastHit
    {
        /// <summary>
        /// 被命中的碰撞体句柄。
        /// </summary>
        public readonly ColliderId Collider;
        /// <summary>
        /// 从射线起点或扫掠体初始中心到命中位置的查询距离。
        /// </summary>
        public readonly float Distance;
        /// <summary>
        /// 射线的交点，或扫掠体到达命中时的中心位置，不一定是障碍表面的接触点。
        /// </summary>
        public readonly Vec3 Point;
        /// <summary>
        /// 命中检测返回的世界空间法线；近似查询返回其代理几何的法线。
        /// </summary>
        public readonly Vec3 Normal;

        /// <summary>
        /// 保存调用方已经求得的命中数据，不校验距离或归一化法线。
        /// </summary>
        public RaycastHit(ColliderId collider, float distance, in Vec3 point, in Vec3 normal)
        {
            Collider = collider;
            Distance = distance;
            Point = point;
            Normal = normal;
        }

        /// <summary>
        /// 表示没有命中的默认结果；应以查询返回值判定命中。
        /// </summary>
        public static RaycastHit Invalid => default;
    }

    /// <summary>
    /// 碰撞世界接口
    ///
    /// 核心职责：
    /// - 管理碰撞体生命周期（Add/Remove/Update）
    /// - 提供碰撞查询（Raycast/Overlap/Sweep）
    /// - 层过滤和层关系判断
    ///
    /// 层系统说明：
    /// - 每个碰撞体有一个层 ID（0-63）
    /// - LayerFilter 控制哪些层可以被检测
    /// - CollisionLayerMatrix 定义层之间的碰撞关系
    /// </summary>
    public interface ICollisionWorld
    {
        /// <summary>
        /// 添加碰撞体
        /// </summary>
        /// <param name="transform">世界变换</param>
        /// <param name="localShape">局部形状</param>
        /// <param name="layerId">层 ID（0-63）</param>
        /// <returns>碰撞体 ID</returns>
        ColliderId Add(in Transform3 transform, in ColliderShape localShape, int layerId);

        /// <summary>
        /// 移除碰撞体
        /// </summary>
        bool Remove(ColliderId id);

        /// <summary>
        /// 更新碰撞体变换
        /// </summary>
        bool UpdateTransform(ColliderId id, in Transform3 transform);

        /// <summary>
        /// 更新碰撞体形状
        /// </summary>
        bool UpdateShape(ColliderId id, in ColliderShape localShape);

        /// <summary>
        /// 更新碰撞体层
        /// </summary>
        bool UpdateLayer(ColliderId id, int layerId);

        /// <summary>
        /// 更新碰撞体变换和形状
        /// </summary>
        bool Update(ColliderId id, in Transform3 transform, in ColliderShape localShape);

        /// <summary>
        /// 查找最大距离内通过查询过滤器的最近射线命中。
        /// </summary>
        /// <param name="ray">射线</param>
        /// <param name="maxDistance">最大距离</param>
        /// <param name="filter">层过滤器</param>
        /// <param name="hit">命中结果</param>
        /// <returns>是否命中</returns>
        bool Raycast(in Ray3 ray, float maxDistance, in Combat.Collision.LayerFilter filter, out RaycastHit hit);

        /// <summary>
        /// 查询世界空间球体的三维重叠；这不是水平圆盘查询。
        /// </summary>
        /// <param name="sphere">球体</param>
        /// <param name="filter">层过滤器</param>
        /// <param name="results">接收追加结果的非空列表；调用方负责清空旧结果。</param>
        /// <returns>本次追加的碰撞体数量。</returns>
        int OverlapSphere(in Sphere sphere, in Combat.Collision.LayerFilter filter, List<ColliderId> results);

        /// <summary>
        /// 检查两个层之间是否应该检测碰撞
        /// 使用 CollisionLayerMatrix 进行层关系判断
        /// </summary>
        /// <param name="layerA">层 A</param>
        /// <param name="layerB">层 B</param>
        /// <returns>是否应该检测碰撞</returns>
        bool ShouldCollide(int layerA, int layerB);

        /// <summary>
        /// 获取碰撞体所在的层
        /// </summary>
        /// <param name="id">碰撞体 ID</param>
        /// <param name="layerId">层 ID（输出）</param>
        /// <returns>是否成功获取</returns>
        bool GetLayer(ColliderId id, out int layerId);
    }

    /// <summary>
    /// 描述只进行平移、不改变姿态的有向盒扫掠起点。
    /// </summary>
    public readonly struct OrientedBoxSweep
    {
        /// <summary>
        /// 移动盒开始扫掠时的世界空间中心。
        /// </summary>
        public readonly Vec3 Center;
        /// <summary>
        /// 世界空间中的盒体右轴。
        /// </summary>
        public readonly Vec3 Right;
        /// <summary>
        /// 世界空间中的盒体上轴。
        /// </summary>
        public readonly Vec3 Up;
        /// <summary>
        /// 世界空间中的盒体前轴。
        /// </summary>
        public readonly Vec3 Forward;
        /// <summary>
        /// 分别沿右、上、前轴的非负半尺寸。
        /// </summary>
        public readonly Vec3 HalfExtents;

        /// <summary>
        /// 保存初始中心，分别归一化三个轴并将负半尺寸分量按零处理。
        /// </summary>
        /// <remarks>调用方需提供正交轴；构造过程不对三个轴重新正交化。</remarks>
        public OrientedBoxSweep(in Vec3 center, in Vec3 right, in Vec3 up, in Vec3 forward, in Vec3 halfExtents)
        {
            Center = center;
            Right = DeterministicMathBridge.Normalize(in right);
            Up = DeterministicMathBridge.Normalize(in up);
            Forward = DeterministicMathBridge.Normalize(in forward);
            HalfExtents = new Vec3(
                MathUtil.Max(0f, halfExtents.X),
                MathUtil.Max(0f, halfExtents.Y),
                MathUtil.Max(0f, halfExtents.Z));
        }
    }

    /// <summary>
    /// 可选的有向盒平移扫掠能力，独立于基础射线查询。
    /// </summary>
    public interface IOrientedBoxSweepCollisionWorld
    {
        /// <summary>
        /// 从盒体初始中心沿指定方向平移盒体，返回距离上限内最近的命中。
        /// </summary>
        /// <param name="box">世界空间的初始中心、局部轴和半尺寸。</param>
        /// <param name="direction">扫掠方向，不表示位移长度。</param>
        /// <param name="maxDistance">允许的最大平移距离。</param>
        /// <param name="filter">候选碰撞体的层和句柄过滤条件。</param>
        /// <param name="hit">命中结果，位置表示命中时的盒体中心。</param>
        /// <returns>找到匹配的命中时返回真。</returns>
        bool SweepOrientedBox(
            in OrientedBoxSweep box,
            in Vec3 direction,
            float maxDistance,
            in Combat.Collision.LayerFilter filter,
            out RaycastHit hit);
    }

    /// <summary>
    /// 可选的球体平移扫掠能力，沿球心路径测试按移动球半径扩张的障碍。
    /// </summary>
    /// <remarks>
    /// 内置实现对球体使用扩张球；对盒体使用轴向扩张近似边角，有向盒保留原旋转；
    /// 对胶囊使用扩张胶囊，并沿用胶囊射线检测的近似。
    /// </remarks>
    public interface ISphereSweepCollisionWorld
    {
        /// <summary>
        /// 沿给定方向扫掠球体，返回距离上限内最近的命中。
        /// </summary>
        /// <param name="start">球心的起始世界坐标。</param>
        /// <param name="direction">扫掠方向，不表示位移长度。</param>
        /// <param name="maxDistance">球心的最大移动距离。</param>
        /// <param name="radius">移动球体的半径。</param>
        /// <param name="filter">候选碰撞体的层和句柄过滤条件。</param>
        /// <param name="hit">命中结果，位置表示命中时的球心。</param>
        /// <returns>找到匹配的命中时返回真。</returns>
        bool SweepSphere(
            in Vec3 start,
            in Vec3 direction,
            float maxDistance,
            float radius,
            in Combat.Collision.LayerFilter filter,
            out RaycastHit hit);
    }

    /// <summary>
    /// 逐项遍历存活碰撞体的内置世界；不使用空间广相索引。
    /// </summary>
    public sealed class NaiveCollisionWorld : ICollisionWorld, IColliderBoundsSource, IOrientedBoxSweepCollisionWorld, ISphereSweepCollisionWorld, IShapeOverlapCollisionWorld, Combat.Collision.ICollisionLayerRelation, ICollisionShapeSnapshotSource
    {
        /// <summary>
        /// 保存注册的局部形状、世界变换和存活状态。
        /// </summary>
        private struct Entry
        {
            public Transform3 Transform;
            public ColliderShape LocalShape;
            public int LayerId;
            public bool Alive;
        }

        private readonly List<Entry> _entries = new List<Entry>(64);
        private int _nextId = 1;
        private readonly CollisionShapeRevisions _shapeRevisions = new CollisionShapeRevisions();
        private readonly Combat.Collision.CollisionLayerMatrix _layerMatrix;

        /// <summary>
        /// 创建不含碰撞体的世界，并初始化默认层关系。
        /// </summary>
        public NaiveCollisionWorld()
        {
            _layerMatrix = new Combat.Collision.CollisionLayerMatrix();
        }

        /// <summary>
        /// 同时更新两个方向的层关系，不修改已登记的碰撞体。
        /// </summary>
        public void SetRelation(int layerA, int layerB, CollisionResponse response)
        {
            _layerMatrix.SetRelation(layerA, layerB, response);
        }

        /// <summary>
        /// 获取两个层的配置关系；越界层返回忽略。
        /// </summary>
        public CollisionResponse GetRelation(int layerA, int layerB)
        {
            return _layerMatrix.GetRelation(layerA, layerB);
        }

        /// <summary>
        /// 判断层对是否允许检测，重叠与阻挡均返回真。
        /// </summary>
        public bool ShouldDetect(int layerA, int layerB)
        {
            return _layerMatrix.ShouldDetect(layerA, layerB);
        }

        /// <summary>
        /// 注册带世界变换的局部碰撞形状，返回此世界新分配的句柄。
        /// </summary>
        public ColliderId Add(in Transform3 transform, in ColliderShape localShape, int layerId)
        {
            var id = new ColliderId(_nextId++);
            _shapeRevisions.Touch(layerId);
            _entries.Add(new Entry { Transform = transform, LocalShape = localShape, LayerId = layerId, Alive = true });
            return id;
        }

        /// <summary>
        /// 将存活条目标为已移除；句柄不存在或已失效时返回假。
        /// </summary>
        public bool Remove(ColliderId id)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Count) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            _shapeRevisions.Touch(e.LayerId);
            e.Alive = false;
            _entries[idx] = e;
            return true;
        }

        /// <summary>
        /// 替换存活碰撞体的世界变换，保留局部形状和层。
        /// </summary>
        public bool UpdateTransform(ColliderId id, in Transform3 transform)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Count) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            if (!e.Transform.Equals(transform)) _shapeRevisions.Touch(e.LayerId);
            e.Transform = transform;
            _entries[idx] = e;
            return true;
        }

        /// <summary>
        /// 替换存活碰撞体的局部形状，保留变换和层。
        /// </summary>
        public bool UpdateShape(ColliderId id, in ColliderShape localShape)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Count) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            if (!e.LocalShape.Equals(localShape)) _shapeRevisions.Touch(e.LayerId);
            e.LocalShape = localShape;
            _entries[idx] = e;
            return true;
        }

        /// <summary>
        /// 更新存活碰撞体的层；层变化会更新新旧两层的形状修订。
        /// </summary>
        public bool UpdateLayer(ColliderId id, int layerId)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Count) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            if (e.LayerId != layerId) { _shapeRevisions.Touch(e.LayerId); _shapeRevisions.Touch(layerId); }
            e.LayerId = layerId;
            _entries[idx] = e;
            return true;
        }

        /// <summary>
        /// 同时更新存活碰撞体的世界变换和局部形状，保留原层。
        /// </summary>
        public bool Update(ColliderId id, in Transform3 transform, in ColliderShape localShape)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Count) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            if (!e.Transform.Equals(transform)) _shapeRevisions.Touch(e.LayerId);
            e.Transform = transform;
            if (!e.LocalShape.Equals(localShape)) _shapeRevisions.Touch(e.LayerId);
            e.LocalShape = localShape;
            _entries[idx] = e;
            return true;
        }

        /// <summary>
        /// 返回独立的后端构造选项，不修改当前世界。
        /// </summary>
        public CollisionWorldOptions CaptureQueryOptions() => new CollisionWorldOptions { BroadphaseType = BroadphaseType.Naive };

        /// <summary>
        /// 读取完整构造值与所选层的修订。
        /// </summary>
        public long CaptureShapes(int includeMask, List<CollisionShapeState> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            var filter = new LayerFilter(includeMask);
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Alive && filter.IsLayerIncluded(entry.LayerId))
                    destination.Add(new CollisionShapeState(new ColliderId(i + 1), entry.Transform, entry.LocalShape, entry.LayerId));
            }
            return _shapeRevisions.Read(includeMask);
        }

        /// <summary>
        /// 查找存活碰撞体的层；句柄不存在或已移除时返回假。
        /// </summary>
        public bool GetLayer(ColliderId id, out int layerId)
        {
            layerId = 0;
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Count) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            layerId = e.LayerId;
            return true;
        }

        /// <summary>
        /// 查询矩阵是否允许检测指定层对，不检查几何是否相交。
        /// </summary>
        public bool ShouldCollide(int layerA, int layerB)
        {
            return _layerMatrix.ShouldDetect(layerA, layerB);
        }

        /// <summary>
        /// 遍历符合过滤条件的形状，返回最大距离内最近的射线命中。
        /// </summary>
        public bool Raycast(in Ray3 ray, float maxDistance, in Combat.Collision.LayerFilter filter, out RaycastHit hit)
        {
            var best = float.PositiveInfinity;
            var bestId = default(ColliderId);
            var bestNormal = Vec3.Zero;

            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (!e.Alive) continue;
                if (!filter.IsLayerIncluded(e.LayerId)) continue;
                if (filter.ShouldIgnore(i + 1)) continue;

                var worldShape = ToWorldShape(in e.Transform, in e.LocalShape);
                if (!CollisionQueries.Raycast(ray, worldShape, out var d, out var n)) continue;
                if (d < 0f || d > maxDistance) continue;

                if (d < best)
                {
                    best = d;
                    bestId = new ColliderId(i + 1);
                    bestNormal = n;
                }
            }

            if (best < float.PositiveInfinity)
            {
                hit = new RaycastHit(bestId, best, ray.GetPoint(best), bestNormal);
                return true;
            }

            hit = default;
            return false;
        }

        /// <summary>
        /// 遍历候选形状并返回盒体在距离上限内的最近平移命中。
        /// </summary>
        public bool SweepOrientedBox(in OrientedBoxSweep box, in Vec3 direction, float maxDistance, in Combat.Collision.LayerFilter filter, out RaycastHit hit)
        {
            var dir = DeterministicMathBridge.Normalize(in direction);
            if (dir.SqrMagnitude <= 0f || maxDistance < 0f)
            {
                hit = default;
                return false;
            }

            var best = float.PositiveInfinity;
            var bestId = default(ColliderId);
            var bestNormal = Vec3.Zero;
            var localRay = new Ray3(Vec3.Zero, OrientedBoxSweepQueries.ToBoxLocal(dir, in box));

            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (!e.Alive) continue;
                if (!filter.IsLayerIncluded(e.LayerId)) continue;
                if (filter.ShouldIgnore(i + 1)) continue;

                var worldShape = ToWorldShape(in e.Transform, in e.LocalShape);
                if (!OrientedBoxSweepQueries.SweepVsShape(in box, in localRay, maxDistance, in worldShape, out var distance, out var candidateNormal)) continue;
                if (distance >= best) continue;

                best = distance;
                bestId = new ColliderId(i + 1);
                bestNormal = candidateNormal;
            }

            if (best < float.PositiveInfinity)
            {
                hit = new RaycastHit(bestId, best, box.Center + dir * best, bestNormal);
                return true;
            }

            hit = default;
            return false;
        }

        /// <summary>
        /// 遍历候选形状并返回球心在距离上限内的最近扫掠命中。
        /// </summary>
        public bool SweepSphere(in Vec3 start, in Vec3 direction, float maxDistance, float radius, in Combat.Collision.LayerFilter filter, out RaycastHit hit)
        {
            var dir = DeterministicMathBridge.Normalize(in direction);
            if (dir.SqrMagnitude <= 0f || maxDistance < 0f)
            {
                hit = default;
                return false;
            }

            var best = float.PositiveInfinity;
            var bestId = default(ColliderId);
            var bestNormal = Vec3.Zero;

            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (!e.Alive) continue;
                if (!filter.IsLayerIncluded(e.LayerId)) continue;
                if (filter.ShouldIgnore(i + 1)) continue;

                var worldShape = ToWorldShape(in e.Transform, in e.LocalShape);
                if (!SphereSweepQueries.SweepVsShape(in start, in dir, maxDistance, radius, in worldShape, out var d, out var n)) continue;
                if (d >= best) continue;

                best = d;
                bestId = new ColliderId(i + 1);
                bestNormal = n;
            }

            if (best < float.PositiveInfinity)
            {
                hit = new RaycastHit(bestId, best, start + dir * best, bestNormal);
                return true;
            }

            hit = default;
            return false;
        }

        /// <summary>
        /// 对世界空间球体与各候选形状做三维重叠检测，按句柄升序追加并返回本次命中数。
        /// </summary>
        public int OverlapSphere(in Sphere sphere, in Combat.Collision.LayerFilter filter, List<ColliderId> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));

            var count = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (!e.Alive) continue;
                if (!filter.IsLayerIncluded(e.LayerId)) continue;
                if (filter.ShouldIgnore(i + 1)) continue;

                var worldShape = ToWorldShape(in e.Transform, in e.LocalShape);
                if (!CollisionQueries.Overlap(sphere, worldShape)) continue;
                results.Add(new ColliderId(i + 1));
                count++;
            }

            return count;
        }

        /// <summary>
        /// 按水平轮廓与候选形状的近似包络判断重叠，按句柄升序追加并返回本次命中数。
        /// </summary>
        public int OverlapShape(in OverlapShapeQuery shape, in Combat.Collision.LayerFilter filter, List<ColliderId> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            if (shape.Kind == OverlapShapeKind.Rectangle
                && (shape.Width <= 0f || shape.Length <= 0f)
                || shape.Kind != OverlapShapeKind.Rectangle && shape.Radius <= 0f)
            {
                return 0;
            }
            var forward = shape.Forward.SqrMagnitude > 0.000001f ? shape.Forward.Normalized : Vec3.Forward;
            var right = Vec3.Cross(Vec3.Up, forward).Normalized;
            if (right.SqrMagnitude <= 0.000001f) right = Vec3.Right;
            var count = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (!e.Alive || !filter.IsLayerIncluded(e.LayerId) || filter.ShouldIgnore(i + 1)) continue;
                var worldShape = ToWorldShape(in e.Transform, in e.LocalShape);
                var center = GetShapeCenter(in worldShape);
                var radius = GetShapeRadius(in worldShape);
                if (!MatchesShape(in shape, in center, radius, in forward, in right)) continue;
                results.Add(new ColliderId(i + 1));
                count++;
            }
            return count;
        }

        /// <summary>
        /// 以世界空间中心和近似包络半径描述各存活形状，按句柄升序追加到列表。
        /// </summary>
        public void CopyColliderBounds(List<ColliderBounds> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (!entry.Alive) continue;
                var shape = ToWorldShape(in entry.Transform, in entry.LocalShape);
                results.Add(new ColliderBounds(new ColliderId(i + 1), GetShapeCenter(in shape), GetShapeRadius(in shape), entry.LayerId));
            }
        }

        internal static Vec3 GetShapeCenter(in ColliderShape shape)
        {
            switch (shape.Type)
            {
                case ColliderShapeType.Sphere: return shape.Sphere.Center;
                case ColliderShapeType.Capsule: return (shape.Capsule.A + shape.Capsule.B) * 0.5f;
                case ColliderShapeType.Aabb: return (shape.Aabb.Min + shape.Aabb.Max) * 0.5f;
                case ColliderShapeType.OBB: return shape.Obb.Center;
                default: return Vec3.Zero;
            }
        }

        internal static float GetShapeRadius(in ColliderShape shape)
        {
            switch (shape.Type)
            {
                case ColliderShapeType.Sphere: return shape.Sphere.Radius;
                case ColliderShapeType.Capsule:
                    return (shape.Capsule.B - shape.Capsule.A).Magnitude * 0.5f + shape.Capsule.Radius;
                case ColliderShapeType.Aabb: return (shape.Aabb.Max - shape.Aabb.Min).Magnitude * 0.5f;
                case ColliderShapeType.OBB: return shape.Obb.HalfExtents.Magnitude;
                default: return 0f;
            }
        }

        private static bool MatchesShape(in OverlapShapeQuery shape, in Vec3 center, float padding, in Vec3 forward, in Vec3 right)
        {
            var relative = center - shape.Anchor;
            relative = new Vec3(relative.X, 0f, relative.Z);
            var radial = relative.Magnitude;
            if (shape.Kind == OverlapShapeKind.Circle) return radial <= shape.Radius + padding;
            if (shape.Kind == OverlapShapeKind.Ring)
                return radial - padding <= shape.Radius && radial + padding >= shape.InnerRadius;
            if (shape.Kind == OverlapShapeKind.Sector)
            {
                if (radial > shape.Radius + padding) return false;
                if (radial <= 0.0001f || shape.HalfAngleDeg >= 179.999f) return true;
                var halfAngle = shape.HalfAngleDeg * (float)(Math.PI / 180.0);
                if (padding > 0f)
                {
                    var tangentDenominator = MathUtil.Sqrt(MathUtil.Max(0f, radial * radial - padding * padding));
                    var paddingAngle = DeterministicMathBridge.Atan2(padding, tangentDenominator);
                    halfAngle = MathUtil.Min((float)Math.PI, halfAngle + paddingAngle);
                }
                var cos = DeterministicMathBridge.Cos(halfAngle);
                return Vec3.Dot(relative, forward) / radial >= cos;
            }

            var localForward = Vec3.Dot(relative, forward);
            var localRight = Vec3.Dot(relative, right);
            var halfWidth = shape.Width * 0.5f;
            var halfLength = shape.Length * 0.5f;
            var minForward = shape.AnchorAtOrigin ? -padding : -halfLength - padding;
            var maxForward = shape.AnchorAtOrigin ? shape.Length + padding : halfLength + padding;
            return localForward >= minForward && localForward <= maxForward && Math.Abs(localRight) <= halfWidth + padding;
        }

        private static ColliderShape ToWorldShape(in Transform3 t, in ColliderShape local)
        {
            switch (local.Type)
            {
                case ColliderShapeType.Sphere:
                {
                    var c = t.TransformPoint(local.Sphere.Center);
                    var r = local.Sphere.Radius * MaxAbsComponent(t.Scale);
                    return ColliderShape.CreateSphere(c, r);
                }
                case ColliderShapeType.Capsule:
                {
                    var a = t.TransformPoint(local.Capsule.A);
                    var b = t.TransformPoint(local.Capsule.B);
                    var r = local.Capsule.Radius * MaxAbsComponent(t.Scale);
                    return ColliderShape.CreateCapsule(a, b, r);
                }
                case ColliderShapeType.Aabb:
                {
                    var aabb = ToWorldAabbConservative(in t, in local.Aabb);
                    return ColliderShape.CreateAabb(aabb.Min, aabb.Max);
                }
                case ColliderShapeType.OBB:
                {
                    var c = t.TransformPoint(local.Obb.Center);
                    var rot = t.Rotation * local.Obb.Rotation;
                    var ext = local.Obb.HalfExtents * MaxAbsComponent(t.Scale);
                    return ColliderShape.CreateObb(c, rot, ext);
                }
                default:
                    return local;
            }
        }

        private static float MaxAbsComponent(in Vec3 v)
        {
            var ax = MathUtil.Abs(v.X);
            var ay = MathUtil.Abs(v.Y);
            var az = MathUtil.Abs(v.Z);
            return MathUtil.Max(ax, MathUtil.Max(ay, az));
        }

        private static Aabb ToWorldAabbConservative(in Transform3 t, in Aabb local)
        {
            var min = local.Min;
            var max = local.Max;

            var c0 = t.TransformPoint(new Vec3(min.X, min.Y, min.Z));
            var c1 = t.TransformPoint(new Vec3(min.X, min.Y, max.Z));
            var c2 = t.TransformPoint(new Vec3(min.X, max.Y, min.Z));
            var c3 = t.TransformPoint(new Vec3(min.X, max.Y, max.Z));
            var c4 = t.TransformPoint(new Vec3(max.X, min.Y, min.Z));
            var c5 = t.TransformPoint(new Vec3(max.X, min.Y, max.Z));
            var c6 = t.TransformPoint(new Vec3(max.X, max.Y, min.Z));
            var c7 = t.TransformPoint(new Vec3(max.X, max.Y, max.Z));

            var wMin = c0;
            wMin = Vec3.Min(wMin, c1);
            wMin = Vec3.Min(wMin, c2);
            wMin = Vec3.Min(wMin, c3);
            wMin = Vec3.Min(wMin, c4);
            wMin = Vec3.Min(wMin, c5);
            wMin = Vec3.Min(wMin, c6);
            wMin = Vec3.Min(wMin, c7);

            var wMax = c0;
            wMax = Vec3.Max(wMax, c1);
            wMax = Vec3.Max(wMax, c2);
            wMax = Vec3.Max(wMax, c3);
            wMax = Vec3.Max(wMax, c4);
            wMax = Vec3.Max(wMax, c5);
            wMax = Vec3.Max(wMax, c6);
            wMax = Vec3.Max(wMax, c7);

            return new Aabb(wMin, wMax);
        }
    }

    /// <summary>
    /// 区域在水平 XZ 平面上使用的查询轮廓类型；实现可以用候选碰撞体的包络近似判断重叠。
    /// </summary>
    public enum OverlapShapeKind
    {
        /// <summary>
        /// 以锚点为圆心、以外半径为边界的圆盘。
        /// </summary>
        Circle = 0,
        /// <summary>
        /// 以锚点为圆心、以朝向为中轴的扇区。
        /// </summary>
        Sector = 1,
        /// <summary>
        /// 以朝向确定纵轴，锚点可位于中心或起始边中点的矩形。
        /// </summary>
        Rectangle = 2,
        /// <summary>
        /// 以锚点为圆心、由内外半径围成的圆环。
        /// </summary>
        Ring = 3,
    }

    /// <summary>
    /// 描述世界空间中的水平范围查询；所用尺寸随形状类型而定，不包含增长或旋转时间轴。
    /// </summary>
    public readonly struct OverlapShapeQuery
    {
        /// <summary>
        /// 决定使用哪些尺寸、方向和锚点规则的范围类型。
        /// </summary>
        public readonly OverlapShapeKind Kind;
        /// <summary>
        /// 查询的世界空间锚点；对端点矩形表示起始边中点，对其他轮廓表示中心。
        /// </summary>
        public readonly Vec3 Anchor;
        /// <summary>
        /// 归一化后的输入朝向，用于确定扇区中轴或矩形纵轴；调用方应提供水平朝向。
        /// </summary>
        public readonly Vec3 Forward;
        /// <summary>
        /// 径向形状的非负外半径，也用于推导缺省的矩形尺寸。
        /// </summary>
        public readonly float Radius;
        /// <summary>
        /// 圆环内半径，限制在零与外半径之间。
        /// </summary>
        public readonly float InnerRadius;
        /// <summary>
        /// 从扇区中轴到边缘的夹角，单位为度，范围为零至一百八十。
        /// </summary>
        public readonly float HalfAngleDeg;
        /// <summary>
        /// 矩形横向完整宽度，两侧相对纵轴对称。
        /// </summary>
        public readonly float Width;
        /// <summary>
        /// 矩形纵向完整长度，不是半长度。
        /// </summary>
        public readonly float Length;
        /// <summary>
        /// 为真时矩形从锚点沿前向延伸整个长度；为假时矩形以锚点居中。其他形状不使用此标记。
        /// </summary>
        public readonly bool AnchorAtOrigin;

        /// <summary>
        /// 创建范围查询并约束尺寸；矩形的非正宽度和长度各自回退到外半径的两倍。
        /// </summary>
        /// <param name="kind">要查询的范围类型。</param>
        /// <param name="anchor">世界空间的中心或矩形起始边中点。</param>
        /// <param name="forward">用于确定轮廓方向的向量。</param>
        /// <param name="radius">外半径，负值按零处理。</param>
        /// <param name="halfAngleDeg">扇区半角，单位为度。</param>
        /// <param name="width">矩形完整宽度。</param>
        /// <param name="length">矩形完整长度。</param>
        /// <param name="anchorAtOrigin">矩形是否从起始边向前延伸。</param>
        /// <param name="innerRadius">圆环内半径，不超过外半径。</param>
        public OverlapShapeQuery(
            OverlapShapeKind kind,
            in Vec3 anchor,
            in Vec3 forward,
            float radius,
            float halfAngleDeg = 0f,
            float width = 0f,
            float length = 0f,
            bool anchorAtOrigin = true,
            float innerRadius = 0f)
        {
            Kind = kind;
            Anchor = anchor;
            Forward = DeterministicMathBridge.Normalize(in forward);
            Radius = MathUtil.Max(0f, radius);
            InnerRadius = MathUtil.Clamp(innerRadius, 0f, Radius);
            HalfAngleDeg = MathUtil.Clamp(halfAngleDeg, 0f, 180f);
            Width = MathUtil.Max(0f, width);
            Length = MathUtil.Max(0f, length);
            if (Kind == OverlapShapeKind.Rectangle)
            {
                if (Width <= 0f) Width = Radius * 2f;
                if (Length <= 0f) Length = Radius * 2f;
            }
            AnchorAtOrigin = anchorAtOrigin;
        }
    }

    /// <summary>
    /// 可选的范围重叠查询能力；非圆形 Area 需要宿主碰撞世界显式实现此接口。
    /// </summary>
    public interface IShapeOverlapCollisionWorld
    {
        /// <summary>
        /// 将与给定轮廓重叠的碰撞体追加到调用方的列表。
        /// </summary>
        /// <param name="shape">当前时刻的世界空间查询轮廓，不表示沿时间的扫掠。</param>
        /// <param name="filter">候选碰撞体的层和句柄过滤条件。</param>
        /// <param name="results">接收追加结果的非空列表；调用方负责清空旧结果。</param>
        /// <returns>本次追加的碰撞体数量。</returns>
        int OverlapShape(
            in OverlapShapeQuery shape,
            in Combat.Collision.LayerFilter filter,
            List<ColliderId> results);
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 基于网格空间划分的碰撞世界
    ///
    /// 使用网格分区加速碰撞查询，支持：
    /// - 层过滤（LayerFilter）
    /// - 层关系矩阵（CollisionLayerMatrix）
    /// </summary>
    public sealed class GridCollisionWorld : ICollisionWorld, IColliderBoundsSource, ICollisionLayerRelation, ICollisionWorldDebugView, ICollisionShapeSnapshotSource, IOrientedBoxSweepCollisionWorld, ISphereSweepCollisionWorld, IShapeOverlapCollisionWorld
    {
        private readonly GridBroadphase _broadphase;
        private readonly int _initialCapacity;
        private readonly float _cellSize;
        private Entry[] _entries;
        private int _nextId = 1;
        private readonly CollisionShapeRevisions _shapeRevisions = new CollisionShapeRevisions();
        private readonly CollisionLayerMatrix _layerMatrix;
        private int[] _queryResults;

        /// <summary>
        /// 保存网格碰撞体的注册数据；广相索引另外保存世界包围盒。
        /// </summary>
        private struct Entry
        {
            public Transform3 Transform;
            public ColliderShape LocalShape;
            public int LayerId;
            public bool Alive;
        }

        /// <summary>
        /// 按格子尺寸和初始条目容量创建空世界，并设置默认层关系。
        /// </summary>
        public GridCollisionWorld(float cellSize = 4f, int initialCapacity = 64)
        {
            _broadphase = new GridBroadphase(cellSize, initialCapacity);
            _initialCapacity = initialCapacity;
            _cellSize = cellSize;
            _entries = new Entry[initialCapacity];
            _layerMatrix = new CollisionLayerMatrix();
            _queryResults = new int[initialCapacity];
        }

        /// <summary>
        /// 对称设置两个层的响应，不改变网格中的碰撞体和查询掩码。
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
        /// 判断指定层对是否允许检测，阻挡与重叠都返回真。
        /// </summary>
        public bool ShouldDetect(int layerA, int layerB)
        {
            return _layerMatrix.ShouldDetect(layerA, layerB);
        }

        /// <summary>
        /// 按句柄升序向列表追加所有存活碰撞体的世界中心和近似包络半径。
        /// </summary>
        public void CopyColliderBounds(List<ColliderBounds> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            for (var i = 0; i < _entries.Length; i++)
            {
                var entry = _entries[i];
                if (!entry.Alive) continue;
                var shape = ToWorldShape(in entry.Transform, in entry.LocalShape);
                results.Add(new ColliderBounds(new ColliderId(i + 1), NaiveCollisionWorld.GetShapeCenter(in shape), NaiveCollisionWorld.GetShapeRadius(in shape), entry.LayerId));
            }
        }

        /// <summary>
        /// 按句柄升序追加存活碰撞体的世界形状，并返回本次追加数。
        /// </summary>
        public int CopyWorldShapes(List<CollisionWorldDebugShape> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            var count = 0;
            for (var i = 0; i < _entries.Length; i++)
            {
                var entry = _entries[i];
                if (!entry.Alive) continue;
                var id = new ColliderId(i + 1);
                var worldShape = ToWorldShape(in entry.Transform, in entry.LocalShape);
                results.Add(new CollisionWorldDebugShape(id, in worldShape, entry.LayerId));
                count++;
            }

            return count;
        }

        /// <summary>
        /// 登记局部形状和世界变换，将世界包围盒写入网格并返回新句柄。
        /// </summary>
        public ColliderId Add(in Transform3 transform, in ColliderShape localShape, int layerId)
        {
            var id = new ColliderId(_nextId++);
            _shapeRevisions.Touch(layerId);

            var worldShape = ToWorldAabb(in transform, in localShape);

            if (_nextId > _entries.Length)
            {
                var newEntries = new Entry[_entries.Length * 2];
                Array.Copy(_entries, newEntries, _entries.Length);
                _entries = newEntries;
                Array.Resize(ref _queryResults, newEntries.Length);
            }

            _entries[id.Value - 1] = new Entry
            {
                Transform = transform,
                LocalShape = localShape,
                LayerId = layerId,
                Alive = true
            };

            _broadphase.Update(id.Value, in worldShape);
            return id;
        }

        /// <summary>
        /// 移除存活条目及其广相索引；句柄不存在或已失效时返回假。
        /// </summary>
        public bool Remove(ColliderId id)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Length) return false;
            if (!_entries[idx].Alive) return false;

            _shapeRevisions.Touch(_entries[idx].LayerId);
            _entries[idx].Alive = false;
            _broadphase.Remove(id.Value);
            return true;
        }

        /// <summary>
        /// 更新存活条目的世界变换并刷新网格包围盒，不修改局部形状或层。
        /// </summary>
        public bool UpdateTransform(ColliderId id, in Transform3 transform)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Length) return false;
            if (!_entries[idx].Alive) return false;

            if (!_entries[idx].Transform.Equals(transform)) _shapeRevisions.Touch(_entries[idx].LayerId);
            _entries[idx].Transform = transform;
            var worldShape = ToWorldAabb(in transform, in _entries[idx].LocalShape);
            _broadphase.Update(id.Value, in worldShape);
            return true;
        }

        /// <summary>
        /// 更新存活条目的局部形状并刷新网格包围盒，不修改变换或层。
        /// </summary>
        public bool UpdateShape(ColliderId id, in ColliderShape localShape)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Length) return false;
            if (!_entries[idx].Alive) return false;

            if (!_entries[idx].LocalShape.Equals(localShape)) _shapeRevisions.Touch(_entries[idx].LayerId);
            _entries[idx].LocalShape = localShape;
            var worldShape = ToWorldAabb(in _entries[idx].Transform, in localShape);
            _broadphase.Update(id.Value, in worldShape);
            return true;
        }

        /// <summary>
        /// 更新存活条目的层，改变层时同步更新新旧两层的形状修订。
        /// </summary>
        public bool UpdateLayer(ColliderId id, int layerId)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Length) return false;
            if (!_entries[idx].Alive) return false;

            if (_entries[idx].LayerId != layerId) { _shapeRevisions.Touch(_entries[idx].LayerId); _shapeRevisions.Touch(layerId); }
            _entries[idx].LayerId = layerId;
            return true;
        }

        /// <summary>
        /// 同时替换存活条目的世界变换和局部形状，并刷新网格包围盒。
        /// </summary>
        public bool Update(ColliderId id, in Transform3 transform, in ColliderShape localShape)
        {
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Length) return false;
            if (!_entries[idx].Alive) return false;

            if (!_entries[idx].Transform.Equals(transform)) _shapeRevisions.Touch(_entries[idx].LayerId);
            _entries[idx].Transform = transform;
            if (!_entries[idx].LocalShape.Equals(localShape)) _shapeRevisions.Touch(_entries[idx].LayerId);
            _entries[idx].LocalShape = localShape;
            var worldShape = ToWorldAabb(in transform, in localShape);
            _broadphase.Update(id.Value, in worldShape);
            return true;
        }

        /// <summary>
        /// 返回独立的后端构造选项，不修改当前世界或共享原配置。
        /// </summary>
        public CollisionWorldOptions CaptureQueryOptions() => new CollisionWorldOptions
        { BroadphaseType = BroadphaseType.Grid, GridCellSize = _cellSize, InitialCapacity = _initialCapacity };

        /// <summary>
        /// 读取完整构造值与所选层的修订。
        /// </summary>
        public long CaptureShapes(int includeMask, List<CollisionShapeState> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            var filter = new LayerFilter(includeMask);
            for (var i = 0; i < _entries.Length; i++)
            {
                var entry = _entries[i];
                if (entry.Alive && filter.IsLayerIncluded(entry.LayerId))
                    destination.Add(new CollisionShapeState(new ColliderId(i + 1), entry.Transform, entry.LocalShape, entry.LayerId));
            }
            return _shapeRevisions.Read(includeMask);
        }

        /// <summary>
        /// 查找存活碰撞体的层；句柄不存在或已失效时返回假。
        /// </summary>
        public bool GetLayer(ColliderId id, out int layerId)
        {
            layerId = 0;
            var idx = id.Value - 1;
            if (idx < 0 || idx >= _entries.Length) return false;
            var e = _entries[idx];
            if (!e.Alive) return false;
            layerId = e.LayerId;
            return true;
        }

        /// <summary>
        /// 查询层矩阵是否允许检测，不进行实际几何判断。
        /// </summary>
        public bool ShouldCollide(int layerA, int layerB)
        {
            return _layerMatrix.ShouldDetect(layerA, layerB);
        }

        /// <summary>
        /// 从网格候选中返回过滤后的最近射线命中；没有命中时返回假。
        /// </summary>
        public bool Raycast(in Ray3 ray, float maxDistance, in LayerFilter filter, out RaycastHit hit)
        {
            var candidates = CollectCandidates(in ray, maxDistance, _queryResults);

            var best = float.PositiveInfinity;
            var bestId = default(ColliderId);
            var bestNormal = Vec3.Zero;

            for (var i = 0; i < candidates; i++)
            {
                var candidateId = _queryResults[i];
                var idx = candidateId - 1;
                if (idx < 0 || idx >= _entries.Length || !_entries[idx].Alive) continue;
                if (!filter.IsLayerIncluded(_entries[idx].LayerId)) continue;
                if (filter.ShouldIgnore(candidateId)) continue;

                var worldShape = ToWorldShape(in _entries[idx].Transform, in _entries[idx].LocalShape);
                if (!CollisionQueries.Raycast(ray, worldShape, out var d, out var n)) continue;
                if (d < 0f || d > maxDistance) continue;

                if (d < best)
                {
                    best = d;
                    bestId = new ColliderId(candidateId);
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
        /// 从网格候选中筛出与世界空间球体重叠的碰撞体，追加到列表并返回本次追加数。
        /// </summary>
        public int OverlapSphere(in Sphere sphere, in LayerFilter filter, List<ColliderId> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));

            var queryAabb = new Aabb(
                sphere.Center - new Vec3(sphere.Radius, sphere.Radius, sphere.Radius),
                sphere.Center + new Vec3(sphere.Radius, sphere.Radius, sphere.Radius));

            var count = _broadphase.Query(in queryAabb, _queryResults, _queryResults.Length);

            var resultCount = 0;
            for (var i = 0; i < count; i++)
            {
                var candidateId = _queryResults[i];
                var idx = candidateId - 1;
                if (idx < 0 || idx >= _entries.Length || !_entries[idx].Alive) continue;
                if (!filter.IsLayerIncluded(_entries[idx].LayerId)) continue;
                if (filter.ShouldIgnore(candidateId)) continue;

                var worldShape = ToWorldShape(in _entries[idx].Transform, in _entries[idx].LocalShape);
                if (!CollisionQueries.Overlap(sphere, worldShape)) continue;

                results.Add(new ColliderId(candidateId));
                resultCount++;
            }

            return resultCount;
        }

        /// <summary>
        /// 用网格收集候选，再按水平轮廓与候选包围盒的近似包络判断重叠。
        /// </summary>
        /// <remarks>结果按候选遍历顺序追加；返回值仅统计本次查询的追加数。</remarks>
        public int OverlapShape(in OverlapShapeQuery shape, in LayerFilter filter, List<ColliderId> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            if (shape.Radius <= 0f && (shape.Width <= 0f || shape.Length <= 0f)) return 0;

            var forward = shape.Forward.SqrMagnitude > 0.000001f
                ? shape.Forward.Normalized
                : Vec3.Forward;
            var right = Vec3.Cross(Vec3.Up, forward).Normalized;
            if (right.SqrMagnitude <= 0.000001f) right = Vec3.Right;

            var queryAabb = BuildShapeAabb(in shape, in forward, in right);
            var count = _broadphase.Query(in queryAabb, _queryResults, _queryResults.Length);
            var resultCount = 0;
            for (var i = 0; i < count; i++)
            {
                var candidateId = _queryResults[i];
                var idx = candidateId - 1;
                if (idx < 0 || idx >= _entries.Length || !_entries[idx].Alive) continue;
                if (!filter.IsLayerIncluded(_entries[idx].LayerId) || filter.ShouldIgnore(candidateId)) continue;

                var bounds = ToWorldAabb(in _entries[idx].Transform, in _entries[idx].LocalShape);
                var center = (bounds.Min + bounds.Max) * 0.5f;
                var extents = (bounds.Max - bounds.Min) * 0.5f;
                var colliderRadius = Math.Max(extents.X, extents.Z);
                if (!MatchesShape(in shape, in center, colliderRadius, in forward, in right)) continue;

                results.Add(new ColliderId(candidateId));
                resultCount++;
            }

            return resultCount;
        }

        private static Aabb BuildShapeAabb(in OverlapShapeQuery shape, in Vec3 forward, in Vec3 right)
        {
            var radius = shape.Radius;
            if (shape.Kind == OverlapShapeKind.Rectangle)
            {
                var halfWidth = shape.Width * 0.5f;
                var halfLength = shape.Length * 0.5f;
                var center = shape.AnchorAtOrigin
                    ? shape.Anchor + forward * halfLength
                    : shape.Anchor;
                var extent = new Vec3(
                    Math.Abs(right.X) * halfWidth + Math.Abs(forward.X) * halfLength,
                    1000f,
                    Math.Abs(right.Z) * halfWidth + Math.Abs(forward.Z) * halfLength);
                return new Aabb(center - extent, center + extent);
            }

            var extentRadius = Math.Max(0f, radius);
            var ext = new Vec3(extentRadius, 1000f, extentRadius);
            return new Aabb(shape.Anchor - ext, shape.Anchor + ext);
        }

        private static bool MatchesShape(
            in OverlapShapeQuery shape,
            in Vec3 center,
            float colliderRadius,
            in Vec3 forward,
            in Vec3 right)
        {
            var relative = center - shape.Anchor;
            relative = new Vec3(relative.X, 0f, relative.Z);
            var radial = MathUtil.Sqrt(relative.SqrMagnitude);
            var padding = Math.Max(0f, colliderRadius);

            if (shape.Kind == OverlapShapeKind.Circle)
                return radial <= shape.Radius + padding;

            if (shape.Kind == OverlapShapeKind.Ring)
                return radial - padding <= shape.Radius && radial + padding >= shape.InnerRadius;

            if (shape.Kind == OverlapShapeKind.Sector)
            {
                if (radial > shape.Radius + padding) return false;
                if (radial <= 0.0001f || shape.HalfAngleDeg >= 179.999f) return true;
                var dot = Vec3.Dot(relative, forward) / radial;
                var halfAngle = shape.HalfAngleDeg * (float)(Math.PI / 180.0);
                var cos = DeterministicMathBridge.Cos(halfAngle);
                /*
                 * 用包络半径放宽扇区夹角，避免只按碰撞体中心判定而漏掉跨越角边的候选。
                 */
                if (padding > 0f)
                {
                    var tangentDenominator = MathUtil.Sqrt(MathUtil.Max(0f, radial * radial - padding * padding));
                    var paddingAngle = DeterministicMathBridge.Atan2(padding, tangentDenominator);
                    cos = DeterministicMathBridge.Cos(MathUtil.Min((float)Math.PI, halfAngle + paddingAngle));
                }
                return dot >= cos;
            }

            var localForward = Vec3.Dot(relative, forward);
            var localRight = Vec3.Dot(relative, right);
            var halfWidth = shape.Width * 0.5f;
            var halfLength = shape.Length * 0.5f;
            var minForward = shape.AnchorAtOrigin ? -padding : -halfLength - padding;
            var maxForward = shape.AnchorAtOrigin ? shape.Length + padding : halfLength + padding;
            return localForward >= minForward && localForward <= maxForward
                && Math.Abs(localRight) <= halfWidth + padding;
        }

        /// <summary>
        /// 用移动盒的扫掠包围盒收集网格候选，返回距离上限内最近的有向盒平移命中。
        /// </summary>
        public bool SweepOrientedBox(in OrientedBoxSweep box, in Vec3 direction, float maxDistance, in LayerFilter filter, out RaycastHit hit)
        {
            var dir = DeterministicMathBridge.Normalize(in direction);
            if (dir.SqrMagnitude <= 0f || maxDistance < 0f)
            {
                hit = default;
                return false;
            }

            /*
             * 沿路径两端的世界坐标扩张查询盒。此处直接使用半尺寸分量，未投影旋转后的盒轴。
             */
            var far = box.Center + dir * maxDistance;
            var he = box.HalfExtents;
            var queryAabb = new Aabb(
                new Vec3(
                    System.Math.Min(box.Center.X, far.X) - he.X,
                    System.Math.Min(box.Center.Y, far.Y) - he.Y,
                    System.Math.Min(box.Center.Z, far.Z) - he.Z),
                new Vec3(
                    System.Math.Max(box.Center.X, far.X) + he.X,
                    System.Math.Max(box.Center.Y, far.Y) + he.Y,
                    System.Math.Max(box.Center.Z, far.Z) + he.Z));
            var count = _broadphase.Query(in queryAabb, _queryResults, _queryResults.Length);

            var best = float.PositiveInfinity;
            var bestId = default(ColliderId);
            var bestNormal = Vec3.Zero;
            var localRay = new Ray3(Vec3.Zero, OrientedBoxSweepQueries.ToBoxLocal(dir, in box));

            for (var i = 0; i < count; i++)
            {
                var candidateId = _queryResults[i];
                var idx = candidateId - 1;
                if (idx < 0 || idx >= _entries.Length || !_entries[idx].Alive) continue;
                if (!filter.IsLayerIncluded(_entries[idx].LayerId)) continue;
                if (filter.ShouldIgnore(candidateId)) continue;

                var worldShape = ToWorldShape(in _entries[idx].Transform, in _entries[idx].LocalShape);
                if (!OrientedBoxSweepQueries.SweepVsShape(in box, in localRay, maxDistance, in worldShape, out var distance, out var candidateNormal)) continue;
                if (distance >= best) continue;

                best = distance;
                bestId = new ColliderId(candidateId);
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
        /// 用球体扫掠的包围盒收集网格候选，返回距离上限内最近的球体扫掠命中。
        /// </summary>
        public bool SweepSphere(in Vec3 start, in Vec3 direction, float maxDistance, float radius, in LayerFilter filter, out RaycastHit hit)
        {
            var dir = DeterministicMathBridge.Normalize(in direction);
            if (dir.SqrMagnitude <= 0f || maxDistance < 0f)
            {
                hit = default;
                return false;
            }

            /*
             * 沿球心路径的各坐标轴向外扩张半径，得到网格候选的查询包围盒。
             */
            var far = start + dir * maxDistance;
            var ext = new Vec3(radius, radius, radius);
            var queryAabb = new Aabb(Vec3.Min(start, far) - ext, Vec3.Max(start, far) + ext);
            var count = _broadphase.Query(in queryAabb, _queryResults, _queryResults.Length);

            var best = float.PositiveInfinity;
            var bestId = default(ColliderId);
            var bestNormal = Vec3.Zero;

            for (var i = 0; i < count; i++)
            {
                var candidateId = _queryResults[i];
                var idx = candidateId - 1;
                if (idx < 0 || idx >= _entries.Length || !_entries[idx].Alive) continue;
                if (!filter.IsLayerIncluded(_entries[idx].LayerId)) continue;
                if (filter.ShouldIgnore(candidateId)) continue;

                var worldShape = ToWorldShape(in _entries[idx].Transform, in _entries[idx].LocalShape);
                if (!SphereSweepQueries.SweepVsShape(in start, in dir, maxDistance, radius, in worldShape, out var d, out var n)) continue;
                if (d > best || d.Equals(best) && candidateId >= bestId.Value) continue;

                best = d;
                bestId = new ColliderId(candidateId);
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

        private int CollectCandidates(in Ray3 ray, float maxDistance, int[] results)
        {
            var far = ray.GetPoint(maxDistance);
            var queryAabb = new Aabb(
                new Vec3(
                    System.Math.Min(ray.Origin.X, far.X),
                    System.Math.Min(ray.Origin.Y, far.Y),
                    System.Math.Min(ray.Origin.Z, far.Z)),
                new Vec3(
                    System.Math.Max(ray.Origin.X, far.X),
                    System.Math.Max(ray.Origin.Y, far.Y),
                    System.Math.Max(ray.Origin.Z, far.Z)));

            return _broadphase.Query(in queryAabb, results, results.Length);
        }

        private static Aabb ToWorldAabb(in Transform3 t, in ColliderShape local)
        {
            var worldShape = ToWorldShape(in t, in local);
            switch (worldShape.Type)
            {
                case ColliderShapeType.Sphere:
                    var r = worldShape.Sphere.Radius;
                    var c = worldShape.Sphere.Center;
                    return new Aabb(c - new Vec3(r, r, r), c + new Vec3(r, r, r));
                case ColliderShapeType.Aabb:
                    return worldShape.Aabb;
                case ColliderShapeType.Capsule:
                    var min = Vec3.Min(worldShape.Capsule.A, worldShape.Capsule.B);
                    var max = Vec3.Max(worldShape.Capsule.A, worldShape.Capsule.B);
                    return new Aabb(min - new Vec3(worldShape.Capsule.Radius, worldShape.Capsule.Radius, worldShape.Capsule.Radius),
                        max + new Vec3(worldShape.Capsule.Radius, worldShape.Capsule.Radius, worldShape.Capsule.Radius));
                case ColliderShapeType.OBB:
                    /*
                     * 将旋转后各盒轴的半尺寸向量投影到世界轴，累加绝对值得到世界包围盒的半尺寸。
                     */
                    worldShape.Obb.GetAxes(out var obbRight, out var obbUp, out var obbForward);
                    var obbHe = worldShape.Obb.HalfExtents;
                    var obbExt = new Vec3(
                        System.Math.Abs(obbRight.X) * obbHe.X + System.Math.Abs(obbUp.X) * obbHe.Y + System.Math.Abs(obbForward.X) * obbHe.Z,
                        System.Math.Abs(obbRight.Y) * obbHe.X + System.Math.Abs(obbUp.Y) * obbHe.Y + System.Math.Abs(obbForward.Y) * obbHe.Z,
                        System.Math.Abs(obbRight.Z) * obbHe.X + System.Math.Abs(obbUp.Z) * obbHe.Y + System.Math.Abs(obbForward.Z) * obbHe.Z);
                    var obbCenter = worldShape.Obb.Center;
                    return new Aabb(obbCenter - obbExt, obbCenter + obbExt);
                default:
                    return new Aabb(Vec3.Zero, Vec3.Zero);
            }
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
            var ax = System.Math.Abs(v.X);
            var ay = System.Math.Abs(v.Y);
            var az = System.Math.Abs(v.Z);
            return System.Math.Max(ax, System.Math.Max(ay, az));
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

            var wMin = Vec3.Min(Vec3.Min(Vec3.Min(c0, c1), Vec3.Min(c2, c3)), Vec3.Min(Vec3.Min(c4, c5), Vec3.Min(c6, c7)));
            var wMax = Vec3.Max(Vec3.Max(Vec3.Max(c0, c1), Vec3.Max(c2, c3)), Vec3.Max(Vec3.Max(c4, c5), Vec3.Max(c6, c7)));

            return new Aabb(wMin, wMax);
        }
    }
}

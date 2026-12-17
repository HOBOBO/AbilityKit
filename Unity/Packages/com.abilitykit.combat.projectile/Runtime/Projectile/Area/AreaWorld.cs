using System;
using System.Collections.Generic;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Pooling;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 管理区域的检测、生命周期和共享认领；调用方推进并接收候选通知。
    /// </summary>
    public sealed partial class AreaWorld
    {
        private static readonly ObjectPool<Area> Pool = Pools.GetPool(
            key: "Area",
            createFunc: () => new Area(),
            defaultCapacity: 16,
            maxSize: 2048);

        private static int CompareCollider(ColliderId a, ColliderId b) => a.Value.CompareTo(b.Value);
        private static readonly IComparer<ColliderId> ColliderComparer = Comparer<ColliderId>.Create(CompareCollider);

        private readonly ICollisionWorld _collision;
        private IProjectileTrackingTargetProvider? _trackingTargetProvider;
        private readonly List<Area> _active = new List<Area>(64);
        private int _nextId = 1;
        private int _nextGroupId = 1;
        private readonly Dictionary<int, AreaGroup> _groups = new Dictionary<int, AreaGroup>();
        private readonly Dictionary<AreaGroupIdentity, int> _groupKeys = new Dictionary<AreaGroupIdentity, int>();
        private readonly List<ColliderBounds> _bounds = new List<ColliderBounds>(64);
        private readonly List<ColliderId> _sweepOverlaps = new List<ColliderId>(16);
        private readonly HashSet<ColliderId> _sweepCandidates = new HashSet<ColliderId>();
        private readonly List<OverlapShapeQuery> _sweepQueries = new List<OverlapShapeQuery>(16);
        private readonly AreaSweepCatalog _sweepCatalog;

        internal void CopyStageStates(List<AreaStageState> destination)
        {
            destination.Clear();
            foreach (var area in _active)
                if (area != null)
                    destination.Add(new AreaStageState(area.Id, area.EnterConsumed, area.BoundarySweep,
                        area.StayIntervalFrames > 0 ? area.NextStayFrame : (int?)null));
        }

        /// <summary>
        /// 创建区域世界并绑定用于检测的碰撞世界。
        /// </summary>
        /// <exception cref="ArgumentNullException">未提供碰撞世界。</exception>
        public AreaWorld(ICollisionWorld collision, AreaSweepCatalog? sweepCatalog = null)
        {
            _collision = collision ?? throw new ArgumentNullException(nameof(collision));
            _sweepCatalog = sweepCatalog ?? new AreaSweepCatalog();
        }

        /// <summary>
        /// 当前活动区域数量，包含等待启用或已消费进入资格的实例。
        /// </summary>
        public int ActiveCount => _active.Count;
        internal bool IsUnused => _active.Count == 0 && _groups.Count == 0 && _nextId == 1 && _nextGroupId == 1;
        /// <summary>
        /// 设置跟随区域查询角色位置所使用的提供者。
        /// </summary>
        public void SetTrackingTargetProvider(IProjectileTrackingTargetProvider provider) => _trackingTargetProvider = provider;

        private void Clear()
        {
            for (var i = _active.Count - 1; i >= 0; i--) RemoveAtSwapBack(i);
            _nextId = 1;
            _nextGroupId = 1;
            _groups.Clear();
            _groupKeys.Clear();
        }

        private static OverlapShapeKind NormalizeSpawnShape(OverlapShapeKind shapeKind) =>
            shapeKind == OverlapShapeKind.Sector || shapeKind == OverlapShapeKind.Rectangle || shapeKind == OverlapShapeKind.Ring
                ? shapeKind
                : OverlapShapeKind.Circle;

        internal string? GetSpawnShapeRejection(OverlapShapeKind shapeKind, bool boundarySweep) =>
            GetShapeRejection(NormalizeSpawnShape(shapeKind), boundarySweep);

        private string? GetShapeRejection(OverlapShapeKind shapeKind, bool boundarySweep)
        {
            if (boundarySweep && (shapeKind != OverlapShapeKind.Rectangle || !(_collision is IColliderBoundsSource)))
                return "Boundary sweep requires a Rectangle and authoritative collider bounds.";
            if (shapeKind != OverlapShapeKind.Circle && !(_collision is IShapeOverlapCollisionWorld))
                return "Non-circular Area requires IShapeOverlapCollisionWorld.";
            return null;
        }

        /// <summary>
        /// 创建活动区域，并在结果列表非空时追加出生通知；不在此处执行重叠检测。
        /// </summary>
        /// <returns>分配给新区域的标识。</returns>
        /// <exception cref="InvalidOperationException">碰撞世界不支持该区域形状，或不满足矩形跨帧扫掠的要求。</exception>
        public AreaId Spawn(in AreaSpawnParams p, int frame, List<AreaSpawnEvent> spawnEvents)
        {
            var shapeKind = NormalizeSpawnShape(p.ShapeKind);
            var rejection = GetShapeRejection(shapeKind, p.BoundarySweep);
            if (rejection != null) throw new InvalidOperationException(rejection);
            if (!p.RectangleGrowth.IsSupported(shapeKind, p.Width, p.Length, p.BoundarySweep))
                throw new InvalidOperationException("Invalid Area rectangle growth configuration.");
            if (!p.RotationSweep.IsSupported(shapeKind, p.Width, p.Length, p.AnchorAtOrigin, p.BoundarySweep, in p.RectangleGrowth))
                throw new InvalidOperationException("Invalid Area rotation sweep configuration.");
            if (p.SweepExtension != null && p.RotationSweep.DurationFrames != 0)
                throw new InvalidOperationException("Area sweep extensions cannot be combined.");
            var definition = p.SweepExtension ?? (p.RotationSweep.DurationFrames == 0 ? null :
                AreaRotationSweep.ToDefinition(Bits(p.RotationSweep.YawDegrees), p.RotationSweep.DurationFrames));
            var forward = p.Forward.SqrMagnitude > 0.000001f ? p.Forward.Normalized : Vec3.Forward;
            if (p.RotationSweep.DurationFrames != 0)
            {
                var flat = new Vec3(p.Forward.X, 0f, p.Forward.Z);
                forward = flat.SqrMagnitude > 0.000001f ? flat.Normalized : Vec3.Forward;
            }
            var initialShape = new OverlapShapeQuery(shapeKind, in p.Center, in forward, p.Radius, p.HalfAngleDeg,
                p.Width, p.Length, p.AnchorAtOrigin, p.InnerRadius);
            var sweep = PrepareSweep(definition, in initialShape, p.BoundarySweep, p.RectangleGrowth.DurationFrames);
            var groupId = p.ClaimTargetsWithinGroup ? GetOrCreateGroup(p.RootContextId, p.GroupKey) : 0;
            var a = Pool.Get();
            a.Id = new AreaId(_nextId++);
            a.OwnerId = p.OwnerId;
            a.Center = p.Center;
            a.Radius = p.InitialRadius > 0f ? Math.Min(p.InitialRadius, p.Radius) : p.Radius;
            a.MaxRadius = p.Radius;
            a.ShapeKind = shapeKind;
            a.InnerRadius = Math.Min(p.InnerRadius, a.Radius);
            a.Forward = forward;
            a.HalfAngleDeg = p.HalfAngleDeg;
            a.Width = p.Width;
            a.Length = p.Length;
            a.RectangleGrowth = p.RectangleGrowth;
            a.SweepDefinition = definition;
            a.Sweep = sweep;
            if (sweep != null) a.SweepClaims ??= new HashSet<int>();
            a.GrowthElapsedFrames = 0;
            a.AnchorAtOrigin = p.AnchorAtOrigin;
            a.RadiusGrowthPerFrame = Math.Max(0f, p.RadiusGrowthPerFrame);
            a.LifetimeFramesLeft = p.LifetimeFrames;
            a.LayerMask = p.CollisionLayerMask;
            a.StayIntervalFrames = p.StayIntervalFrames;
            a.NextStayFrame = p.StayIntervalFrames > 0 ? frame : 0;
            a.ArmFrame = frame + p.ArmDelayFrames;
            a.IsArmed = p.ArmDelayFrames == 0;
            a.ConsumeOnFirstEnter = p.ConsumeOnFirstEnter;
            a.FollowOwner = p.FollowOwner;
            a.FollowActorId = p.FollowActorId > 0 ? p.FollowActorId : p.OwnerId;
            a.GroupId = groupId;
            a.BoundarySweep = p.BoundarySweep;
            if (a.FollowOwner && _trackingTargetProvider != null && _trackingTargetProvider.TryGetTrackingTargetPosition(a.FollowActorId, out var ownerPosition))
                a.FollowOffset = p.Center - ownerPosition;
            else
                a.FollowOffset = Vec3.Zero;

            _active.Add(a);
            spawnEvents?.Add(new AreaSpawnEvent(a.Id, a.OwnerId, frame, a.Center, a.Radius));
            return a.Id;
        }

        /// <summary>
        /// 主动移除活动区域并追加到期通知，不逐个追加重叠碰撞体的退出通知；不存在时返回假。
        /// </summary>
        public bool Despawn(AreaId id, int frame, List<AreaExpireEvent> expireEvents)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                var a = _active[i];
                if (a == null) continue;
                if (a.Id.Value != id.Value) continue;

                expireEvents?.Add(new AreaExpireEvent(a.Id, a.OwnerId, frame));
                RemoveAtSwapBack(i);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 检查区域仍可接受进入，且只在一次性配置下关闭进入资格；此入口不检查目标身份或认领组。
        /// </summary>
        public bool TryConsumeEnter(AreaId id)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                var a = _active[i];
                if (a == null || a.Id.Value != id.Value) continue;
                if (a.EnterConsumed) return false;
                if (a.ConsumeOnFirstEnter) a.EnterConsumed = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 检查活动区域和正目标标识，并在分组内认领该角色；已认领的角色或已消费的区域返回假。
        /// 旋转区域也会拒绝本次挥动已接受的角色。接受时可按配置关闭资格，不检查物理重叠，也不移除区域。
        /// </summary>
        public bool TryAcceptEnter(AreaId id, int targetActorId)
        {
            if (targetActorId <= 0) return false;
            for (var i = 0; i < _active.Count; i++)
            {
                var area = _active[i];
                if (area == null || area.Id.Value != id.Value || area.EnterConsumed) continue;
                var sweepClaims = area.Sweep != null ? area.SweepClaims : null;
                if (sweepClaims != null && sweepClaims.Contains(targetActorId)) return false;
                if (area.GroupId > 0)
                {
                    /*
                     * 分组区域必须能找到资格组；若组缺失，拒绝进入，避免绕过跨区域认领约束。
                     */
                    if (!_groups.TryGetValue(area.GroupId, out var group)) return false;
                    if (group.ClaimedTargets.Contains(targetActorId)) return false;
                    group.ClaimedTargets.Add(targetActorId);
                }
                sweepClaims?.Add(targetActorId);
                if (area.ConsumeOnFirstEnter) area.EnterConsumed = true;
                return true;
            }
            return false;
        }

        private int GetOrCreateGroup(long rootContextId, int groupKey)
        {
            if (rootContextId == 0L || groupKey <= 0) throw new ArgumentOutOfRangeException(nameof(groupKey), "Grouped Area claims require a root context and positive group key.");
            var key = new AreaGroupIdentity(rootContextId, groupKey);
            if (_groupKeys.TryGetValue(key, out var existing)) return existing;
            var id = _nextGroupId++;
            if (id <= 0) throw new InvalidOperationException("Area group id space exhausted.");
            _groups.Add(id, new AreaGroup(rootContextId, groupKey));
            _groupKeys.Add(key, id);
            return id;
        }

        /// <summary>
        /// 使用根上下文和组键标识共享资格组，使不同上下文可以复用同一个键。
        /// </summary>
        private readonly struct AreaGroupIdentity : IEquatable<AreaGroupIdentity>
        {
            private readonly long _rootContextId;
            private readonly int _groupKey;

            public AreaGroupIdentity(long rootContextId, int groupKey)
            {
                _rootContextId = rootContextId;
                _groupKey = groupKey;
            }

            public bool Equals(AreaGroupIdentity other) => _rootContextId == other._rootContextId && _groupKey == other._groupKey;
            public override bool Equals(object obj) => obj is AreaGroupIdentity other && Equals(other);
            public override int GetHashCode() => unchecked((_rootContextId.GetHashCode() * 397) ^ _groupKey);
        }

        internal bool IsActive(AreaId id)
        {
            for (var index = 0; index < _active.Count; index++)
                if (_active[index].Id.Value == id.Value) return true;
            return false;
        }

        /// <summary>
        /// 静默移除区域，不生成到期或离开通知；用于失败生成的补偿，玩法移除应使用 <see cref="Despawn"/>。
        /// </summary>
        public bool Cancel(AreaId id)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                var a = _active[i];
                if (a == null || a.Id.Value != id.Value) continue;
                RemoveAtSwapBack(i);
                return true;
            }

            return false;
        }

        /// <summary>
        /// 推进一次区域检测，结算寿命、启用、跟随与重叠历史，并向非空的分类列表追加通知。
        /// 进入通知是候选，不自动消费进入资格；步进不回填遗漏帧。
        /// </summary>
        public void Tick(
            int frame,
            List<AreaEnterEvent> enterEvents,
            List<AreaStayEvent> stayEvents,
            List<AreaExitEvent> exitEvents,
            List<AreaExpireEvent> expireEvents)
        {
            if (_active.Count == 0) return;

            _bounds.Clear();
            for (var k = 0; k < _active.Count; k++)
            {
                if (!_active[k].BoundarySweep) continue;
                ((IColliderBoundsSource)_collision).CopyColliderBounds(_bounds);
                _bounds.Sort((a, b) => a.Collider.Value.CompareTo(b.Collider.Value));
                break;
            }

            for (int i = 0; i < _active.Count; i++)
            {
                var a = _active[i];
                if (a == null)
                {
                    RemoveAtSwapBack(i);
                    i--;
                    continue;
                }

                if (a.LifetimeFramesLeft <= 0)
                {
                    /*
                     * 自然到期在本帧检测前结算；先为上次重叠集合记录离开，再记录到期。
                     */
                    var prev = a.GetPrevList();
                    for (int k = 0; k < prev.Count; k++)
                    {
                        exitEvents?.Add(new AreaExitEvent(a.Id, a.OwnerId, prev[k], frame));
                    }

                    expireEvents?.Add(new AreaExpireEvent(a.Id, a.OwnerId, frame));
                    RemoveAtSwapBack(i);
                    i--;
                    continue;
                }

                /*
                 * 启用前保持重叠历史为空；因此首次启用检测会为已经在区域内的碰撞体记录进入候选。
                 */
                if (!a.IsArmed && frame >= a.ArmFrame)
                {
                    a.IsArmed = true;
                    a.GetPrevList().Clear();
                }

                if (!a.IsArmed)
                {
                    a.GetPrevList().Clear();
                    a.SweepReady = false;
                    a.PreviousPositions.Clear();
                    AdvanceGrowth(a);
                    a.LifetimeFramesLeft--;
                    continue;
                }

                if (a.FollowOwner)
                {
                    if (_trackingTargetProvider == null || !_trackingTargetProvider.TryGetTrackingTargetPosition(a.FollowActorId, out var ownerPosition))
                    {
                        expireEvents?.Add(new AreaExpireEvent(a.Id, a.OwnerId, frame));
                        RemoveAtSwapBack(i);
                        i--;
                        continue;
                    }
                    a.Center = ownerPosition + a.FollowOffset;
                }

                /*
                 * 生成及恢复已核对形状能力；只有圆形走球体重叠。
                 */
                var curr = a.GetCurrListAndClear();
                var filter = new LayerFilter(a.LayerMask);
                var prevList = a.GetPrevList();
                var hasSweep = a.Sweep != null;
                int count;
                if (a.ShapeKind != OverlapShapeKind.Circle)
                {
                    a.RectangleGrowth.Evaluate(a.Width, a.Length, a.GrowthElapsedFrames, out var width, out var length);
                    var shape = new OverlapShapeQuery(
                        a.ShapeKind,
                        in a.Center,
                        in a.Forward,
                        a.Radius,
                        a.HalfAngleDeg,
                        width,
                        length,
                        a.AnchorAtOrigin,
                        a.InnerRadius);
                    if (a.Sweep != null)
                    {
                        _sweepQueries.Clear();
                        _sweepCandidates.Clear();
                        if (a.SweepReady && a.SweepElapsedFrames < int.MaxValue) a.SweepElapsedFrames++;
                        var endpoint = a.Sweep.Evaluate(in shape, in a.PreviousCenter, a.SweepElapsedFrames, _sweepQueries);
                        if (endpoint.Kind != shape.Kind || _sweepQueries.Count > 128 || (a.SweepElapsedFrames == 0 && _sweepQueries.Count != 0))
                            throw new InvalidOperationException("Area sweep returned an invalid query batch.");
                        foreach (var query in _sweepQueries)
                            if (query.Kind != shape.Kind) throw new InvalidOperationException("Area sweep changed query kind.");
                        CollectSweepEnters(a, frame, in filter, prevList, enterEvents);
                        shape = endpoint;
                        a.PreviousCenter = a.Center;
                        a.SweepReady = true;
                    }
                    count = ((IShapeOverlapCollisionWorld)_collision).OverlapShape(in shape, in filter, curr);
                }
                else
                {
                    count = _collision.OverlapSphere(new Sphere(a.Center, a.Radius), in filter, curr);
                }
                if (count > 1)
                {
                    curr.Sort(CompareCollider);
                }

                /*
                 * 按碰撞体标识归并两次检测的有序结果，只记录集合差；共同项继续保留重叠关系。
                 */
                var pi = 0;
                var ci = 0;

                while (pi < prevList.Count || ci < curr.Count)
                {
                    if (pi >= prevList.Count)
                    {
                        /*
                         * 上次重叠已经遍历完，当前剩余项都是新增重叠；已消费的区域不再产生进入候选。
                         */
                        for (; ci < curr.Count; ci++)
                        {
                            if (!a.EnterConsumed && (!hasSweep || !_sweepCandidates.Contains(curr[ci])))
                                enterEvents?.Add(new AreaEnterEvent(a.Id, a.OwnerId, curr[ci], frame));
                        }
                        break;
                    }

                    if (ci >= curr.Count)
                    {
                        /*
                         * 当前重叠已经遍历完，上次剩余项均已离开。
                         */
                        for (; pi < prevList.Count; pi++)
                        {
                            exitEvents?.Add(new AreaExitEvent(a.Id, a.OwnerId, prevList[pi], frame));
                        }
                        break;
                    }

                    var pv = prevList[pi];
                    var cv = curr[ci];
                    if (pv.Value == cv.Value)
                    {
                        pi++;
                        ci++;
                        continue;
                    }

                    if (pv.Value < cv.Value)
                    {
                        exitEvents?.Add(new AreaExitEvent(a.Id, a.OwnerId, pv, frame));
                        pi++;
                        continue;
                    }

                    if (!a.EnterConsumed && (!hasSweep || !_sweepCandidates.Contains(cv)))
                        enterEvents?.Add(new AreaEnterEvent(a.Id, a.OwnerId, cv, frame));
                    ci++;
                }

                if (a.BoundarySweep)
                    CollectSweptCrossings(a, frame, curr, prevList, enterEvents);

                /*
                 * 到达停留帧时遍历当前全部重叠项，包括本帧新进入者；下次触发帧从本帧起算。
                 */
                if (a.StayIntervalFrames > 0 && frame >= a.NextStayFrame)
                {
                    for (int k = 0; k < curr.Count; k++)
                    {
                        stayEvents?.Add(new AreaStayEvent(a.Id, a.OwnerId, curr[k], frame));
                    }

                    a.NextStayFrame = frame + a.StayIntervalFrames;
                }

                /*
                 * 交换本帧与上帧的缓冲区，保留下一次差分所需的历史并复用列表。
                 */
                a.SwapLists();

                AdvanceGrowth(a);
                a.LifetimeFramesLeft--;
            }
        }

        private static void AdvanceGrowth(Area area)
        {
            if (area.RadiusGrowthPerFrame > 0f)
                area.Radius = Math.Min(area.Radius + area.RadiusGrowthPerFrame, area.MaxRadius);
            if (area.GrowthElapsedFrames < area.RectangleGrowth.DurationFrames)
                area.GrowthElapsedFrames++;
        }

        internal IAreaSweep? PrepareSweep(AreaSweepDefinition? definition, in OverlapShapeQuery shape, bool boundarySweep, int growthDuration)
        {
            if (definition == null) return null;
            if (boundarySweep || growthDuration != 0 || shape.Kind == OverlapShapeKind.Circle || !(_collision is IShapeOverlapCollisionWorld))
                throw new InvalidOperationException("Area sweep requires a non-circular overlap shape without growth or boundary crossing.");
            return _sweepCatalog.Create(definition, in shape);
        }

        private void CollectSweepEnters(Area area, int frame, in LayerFilter filter,
            List<ColliderId> previous, List<AreaEnterEvent>? events)
        {
            if (area.EnterConsumed || events == null) return;
            var collision = (IShapeOverlapCollisionWorld)_collision;
            foreach (var query in _sweepQueries)
            {
                _sweepOverlaps.Clear();
                collision.OverlapShape(in query, in filter, _sweepOverlaps);
                _sweepOverlaps.Sort(CompareCollider);
                foreach (var collider in _sweepOverlaps)
                    if (previous.BinarySearch(collider, ColliderComparer) < 0 && _sweepCandidates.Add(collider))
                        events.Add(new AreaEnterEvent(area.Id, area.OwnerId, collider, frame));
            }
        }

        private void CollectSweptCrossings(Area area, int frame, List<ColliderId> current,
            List<ColliderId> previous, List<AreaEnterEvent> events)
        {
            var filter = new LayerFilter(area.LayerMask);
            var right = Vec3.Cross(Vec3.Up, area.Forward).Normalized;
            foreach (var sample in _bounds)
            {
                if (!filter.IsLayerIncluded(sample.LayerId)) continue;
                if (!area.EnterConsumed && area.SweepReady &&
                    previous.BinarySearch(sample.Collider, ColliderComparer) < 0 &&
                    current.BinarySearch(sample.Collider, ColliderComparer) < 0 &&
                    area.PreviousPositions.TryGetValue(sample.Collider.Value, out var oldPosition))
                {
                    var start = oldPosition - area.PreviousCenter;
                    var end = sample.Center - area.Center;
                    var x0 = Vec3.Dot(start, right);
                    var x1 = Vec3.Dot(end, right);
                    /*
                     * 只补报沿矩形右轴从一侧完整穿到另一侧的运动段，避免把擦过端部误判为内外穿越。
                     */
                    var halfWidth = area.Width * 0.5f + sample.Radius;
                    if ((x0 < -halfWidth && x1 > halfWidth || x0 > halfWidth && x1 < -halfWidth) &&
                        SegmentIntersectsRectangle(x0, Vec3.Dot(start, area.Forward),
                            x1, Vec3.Dot(end, area.Forward), halfWidth,
                            area.Length * 0.5f + sample.Radius, area.AnchorAtOrigin ? area.Length * 0.5f : 0f))
                        events?.Add(new AreaEnterEvent(area.Id, area.OwnerId, sample.Collider, frame, x1 > x0 ? 1 : -1));
                }
            }
            area.PreviousPositions.Clear();
            foreach (var sample in _bounds)
                if (filter.IsLayerIncluded(sample.LayerId)) area.PreviousPositions[sample.Collider.Value] = sample.Center;
            area.PreviousCenter = area.Center;
            area.SweepReady = true;
        }

        private static bool SegmentIntersectsRectangle(float x0, float z0, float x1, float z1,
            float halfWidth, float halfLength, float lengthOffset)
        {
            var t0 = 0f;
            var t1 = 1f;
            return ClipSlab(x0, x1 - x0, -halfWidth, halfWidth, ref t0, ref t1) &&
                   ClipSlab(z0, z1 - z0, lengthOffset - halfLength, lengthOffset + halfLength, ref t0, ref t1);
        }

        private static bool ClipSlab(float start, float delta, float min, float max, ref float t0, ref float t1)
        {
            if (Math.Abs(delta) <= 0.000001f) return start >= min && start <= max;
            var a = (min - start) / delta;
            var b = (max - start) / delta;
            if (a > b) { var tmp = a; a = b; b = tmp; }
            t0 = Math.Max(t0, a);
            t1 = Math.Min(t1, b);
            return t0 <= t1;
        }

        private void RemoveAtSwapBack(int index)
        {
            var last = _active.Count - 1;
            var a = _active[index];
            if (index != last)
            {
                _active[index] = _active[last];
            }
            _active.RemoveAt(last);

            if (a != null)
            {
                if (a.GroupId > 0 && _groups.TryGetValue(a.GroupId, out var group))
                {
                    var hasMember = false;
                    for (var i = 0; i < _active.Count; i++)
                    {
                        if (_active[i].GroupId == a.GroupId) { hasMember = true; break; }
                    }
                    if (!hasMember)
                    {
                        _groups.Remove(a.GroupId);
                        _groupKeys.Remove(new AreaGroupIdentity(group.RootContextId, group.GroupKey));
                    }
                }
                Pool.Release(a);
            }
        }

        /// <summary>
        /// 区域世界内部复用的活动实例，持有运行几何、寿命、资格与相邻检测步的历史。
        /// </summary>
        private sealed class Area : IPoolable
        {
            public AreaId Id;
            public int OwnerId;
            public Vec3 Center;
            public float Radius;
            public float InnerRadius;
            public float MaxRadius;
            public float RadiusGrowthPerFrame;
            public OverlapShapeKind ShapeKind;
            public Vec3 Forward;
            public float HalfAngleDeg;
            public float Width;
            public float Length;
            public AreaRectangleGrowth RectangleGrowth;
            public int GrowthElapsedFrames;
            public AreaSweepDefinition? SweepDefinition;
            public IAreaSweep? Sweep;
            public int SweepElapsedFrames;
            public HashSet<int>? SweepClaims;
            public bool AnchorAtOrigin;
            public int LifetimeFramesLeft;
            public int LayerMask;

            public int StayIntervalFrames;
            public int NextStayFrame;
            public int ArmFrame;
            public bool IsArmed;
            public bool ConsumeOnFirstEnter;
            public bool EnterConsumed;
            public bool FollowOwner;
            public Vec3 FollowOffset;
            public int FollowActorId;
            public int GroupId;
            public bool BoundarySweep;
            public bool SweepReady;
            public Vec3 PreviousCenter;
            public readonly Dictionary<int, Vec3> PreviousPositions = new Dictionary<int, Vec3>();

            private readonly List<ColliderId> _hitsA = new List<ColliderId>(8);
            private readonly List<ColliderId> _hitsB = new List<ColliderId>(8);
            private bool _aIsPrev = true;

            public List<ColliderId> GetPrevList() => _aIsPrev ? _hitsA : _hitsB;
            public List<ColliderId> GetCurrListAndClear()
            {
                var curr = _aIsPrev ? _hitsB : _hitsA;
                curr.Clear();
                return curr;
            }

            public void SwapLists()
            {
                _aIsPrev = !_aIsPrev;
            }

            void IPoolable.OnPoolGet() { }

            void IPoolable.OnPoolRelease()
            {
                Id = default;
                OwnerId = 0;
                Center = Vec3.Zero;
                Radius = 0f;
                InnerRadius = 0f;
                MaxRadius = 0f;
                RadiusGrowthPerFrame = 0f;
                ShapeKind = OverlapShapeKind.Circle;
                Forward = Vec3.Forward;
                HalfAngleDeg = 0f;
                Width = 0f;
                Length = 0f;
                RectangleGrowth = default;
                GrowthElapsedFrames = 0;
                SweepDefinition = null;
                Sweep = null;
                SweepElapsedFrames = 0;
                SweepClaims?.Clear();
                AnchorAtOrigin = true;
                LifetimeFramesLeft = 0;
                LayerMask = 0;
                StayIntervalFrames = 0;
                NextStayFrame = 0;
                ArmFrame = 0;
                IsArmed = false;
                ConsumeOnFirstEnter = false;
                EnterConsumed = false;
                FollowOwner = false;
                FollowOffset = Vec3.Zero;
                FollowActorId = 0;
                GroupId = 0;
                BoundarySweep = false;
                SweepReady = false;
                PreviousCenter = Vec3.Zero;
                PreviousPositions.Clear();
                _hitsA.Clear();
                _hitsB.Clear();
                _aIsPrev = true;
            }

            void IPoolable.OnPoolDestroy()
            {
                ((IPoolable)this).OnPoolRelease();
            }
        }
    }

    /// <summary>
    /// 保存同一根上下文和组键所共享的目标认领集合；最后一个成员移除时由世界清理。
    /// </summary>
    internal sealed class AreaGroup
    {
        public readonly long RootContextId;
        public readonly int GroupKey;
        public readonly HashSet<int> ClaimedTargets = new HashSet<int>();
        public AreaGroup(long rootContextId, int groupKey) { RootContextId = rootContextId; GroupKey = groupKey; }
    }

}

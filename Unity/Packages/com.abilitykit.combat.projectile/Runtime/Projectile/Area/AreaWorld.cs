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

        internal void CopyStageStates(List<AreaStageState> destination)
        {
            destination.Clear();
            foreach (var area in _active)
                if (area != null)
                    destination.Add(new AreaStageState(area.Id, area.EnterConsumed, area.BoundarySweep,
                        area.StayIntervalFrames > 0 ? area.NextStayFrame : (int?)null));
        }

        public AreaWorld(ICollisionWorld collision)
        {
            _collision = collision ?? throw new ArgumentNullException(nameof(collision));
        }

        public int ActiveCount => _active.Count;
        internal bool IsUnused => _active.Count == 0 && _groups.Count == 0 && _nextId == 1 && _nextGroupId == 1;
        public void SetTrackingTargetProvider(IProjectileTrackingTargetProvider provider) => _trackingTargetProvider = provider;

        private void Clear()
        {
            for (var i = _active.Count - 1; i >= 0; i--) RemoveAtSwapBack(i);
            _nextId = 1;
            _nextGroupId = 1;
            _groups.Clear();
            _groupKeys.Clear();
        }

        public AreaId Spawn(in AreaSpawnParams p, int frame, List<AreaSpawnEvent> spawnEvents)
        {
            if (p.BoundarySweep && (p.ShapeKind != OverlapShapeKind.Rectangle || !(_collision is IColliderBoundsSource)))
                throw new InvalidOperationException("Boundary sweep requires a Rectangle and authoritative collider bounds.");
            var groupId = p.ClaimTargetsWithinGroup ? GetOrCreateGroup(p.RootContextId, p.GroupKey) : 0;
            var a = Pool.Get();
            a.Id = new AreaId(_nextId++);
            a.OwnerId = p.OwnerId;
            a.Center = p.Center;
            a.Radius = p.InitialRadius > 0f ? Math.Min(p.InitialRadius, p.Radius) : p.Radius;
            a.MaxRadius = p.Radius;
            a.ShapeKind = p.ShapeKind == OverlapShapeKind.Sector || p.ShapeKind == OverlapShapeKind.Rectangle || p.ShapeKind == OverlapShapeKind.Ring
                ? p.ShapeKind
                : OverlapShapeKind.Circle;
            a.InnerRadius = Math.Min(p.InnerRadius, a.Radius);
            a.Forward = p.Forward.SqrMagnitude > 0.000001f ? p.Forward.Normalized : Vec3.Forward;
            a.HalfAngleDeg = p.HalfAngleDeg;
            a.Width = p.Width;
            a.Length = p.Length;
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

        /// <summary>Atomically accepts at most one Enter event for an opt-in one-shot Area.</summary>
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

        public bool TryAcceptEnter(AreaId id, int targetActorId)
        {
            if (targetActorId <= 0) return false;
            for (var i = 0; i < _active.Count; i++)
            {
                var area = _active[i];
                if (area == null || area.Id.Value != id.Value || area.EnterConsumed) continue;
                if (area.GroupId > 0)
                {
                    // A grouped Area must always resolve to a live group. Silently
                    // accepting an orphan would bypass the cross-Area claim gate.
                    if (!_groups.TryGetValue(area.GroupId, out var group)) return false;
                    if (group.ClaimedTargets.Contains(targetActorId)) return false;
                    group.ClaimedTargets.Add(targetActorId);
                }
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
        /// Removes an area without producing an expire event. This is reserved for
        /// failed spawn compensation; gameplay removal must use <see cref="Despawn"/>.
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
                    // 为当前仍在范围内的目标发送退出事件。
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

                // Keep the previous overlap set empty until arming. The first armed
                // query therefore produces Enter for targets already standing inside.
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
                    if (a.RadiusGrowthPerFrame > 0f)
                        a.Radius = Math.Min(a.Radius + a.RadiusGrowthPerFrame, a.MaxRadius);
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

                // 查询当前重叠目标。
                var curr = a.GetCurrListAndClear();
                var filter = new LayerFilter(a.LayerMask);
                int count;
                if (a.ShapeKind != OverlapShapeKind.Circle && _collision is IShapeOverlapCollisionWorld shapeWorld)
                {
                    var shape = new OverlapShapeQuery(
                        a.ShapeKind,
                        in a.Center,
                        in a.Forward,
                        a.Radius,
                        a.HalfAngleDeg,
                        a.Width,
                        a.Length,
                        a.AnchorAtOrigin,
                        a.InnerRadius);
                    count = shapeWorld.OverlapShape(in shape, in filter, curr);
                }
                else
                {
                    count = _collision.OverlapSphere(new Sphere(a.Center, a.Radius), in filter, curr);
                }
                if (count > 1)
                {
                    curr.Sort(CompareCollider);
                }

                // 对比上一帧和当前帧，生成进入/退出事件。
                var prevList = a.GetPrevList();
                var pi = 0;
                var ci = 0;

                while (pi < prevList.Count || ci < curr.Count)
                {
                    if (pi >= prevList.Count)
                    {
                        // 剩余当前项都是进入目标。
                        for (; ci < curr.Count; ci++)
                        {
                            if (!a.EnterConsumed) enterEvents?.Add(new AreaEnterEvent(a.Id, a.OwnerId, curr[ci], frame));
                        }
                        break;
                    }

                    if (ci >= curr.Count)
                    {
                        // 剩余上一帧项都是退出目标。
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

                    if (!a.EnterConsumed) enterEvents?.Add(new AreaEnterEvent(a.Id, a.OwnerId, cv, frame));
                    ci++;
                }

                if (a.BoundarySweep)
                    CollectSweptCrossings(a, frame, curr, prevList, enterEvents);

                // 按间隔发送 Stay 事件。
                if (a.StayIntervalFrames > 0 && frame >= a.NextStayFrame)
                {
                    for (int k = 0; k < curr.Count; k++)
                    {
                        stayEvents?.Add(new AreaStayEvent(a.Id, a.OwnerId, curr[k], frame));
                    }

                    a.NextStayFrame = frame + a.StayIntervalFrames;
                }

                // 交换上一帧和当前帧列表，供下一帧使用。
                a.SwapLists();

                if (a.RadiusGrowthPerFrame > 0f)
                    a.Radius = Math.Min(a.Radius + a.RadiusGrowthPerFrame, a.MaxRadius);
                a.LifetimeFramesLeft--;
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
                    // Cross the entire thickness in the normal direction, rather than
                    // report a tangent pass along an end cap as inward/outward.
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

    internal sealed class AreaGroup
    {
        public readonly long RootContextId;
        public readonly int GroupKey;
        public readonly HashSet<int> ClaimedTargets = new HashSet<int>();
        public AreaGroup(long rootContextId, int groupKey) { RootContextId = rootContextId; GroupKey = groupKey; }
    }

}

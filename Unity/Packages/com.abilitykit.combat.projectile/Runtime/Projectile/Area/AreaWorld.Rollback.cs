using System;
using System.Collections.Generic;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using MemoryPack;

namespace AbilityKit.Combat.Projectile
{
    public sealed partial class AreaWorld
    {
        /// <summary>
        /// 导出指定帧的区域状态，不包含服务通知队列。
        /// </summary>
        public byte[] ExportRollback(int frame) => MemoryPackSerializer.Serialize(CaptureState(frame));

        /// <summary>
        /// 保留活动区域处理顺序，并固定资格组、目标认领和跨帧位置采样的序列化顺序。
        /// </summary>
        internal AreaWorldSnapshot CaptureState(int frame)
        {
            var items = new AreaSnapshotItem[_active.Count];
            for (var i = 0; i < _active.Count; i++)
            {
                var a = _active[i];
                items[i] = new AreaSnapshotItem(a.Id.Value, a.OwnerId,
                    Bits(a.Center.X), Bits(a.Center.Y), Bits(a.Center.Z), Bits(a.Radius), Bits(a.MaxRadius),
                    Bits(a.RadiusGrowthPerFrame), (int)a.ShapeKind, Bits(a.Forward.X), Bits(a.Forward.Y), Bits(a.Forward.Z),
                    Bits(a.HalfAngleDeg), Bits(a.Width), Bits(a.Length), a.AnchorAtOrigin ? 1 : 0,
                    a.LifetimeFramesLeft, a.LayerMask, a.StayIntervalFrames, a.NextStayFrame, a.ArmFrame,
                    a.IsArmed ? 1 : 0, a.ConsumeOnFirstEnter ? 1 : 0, a.EnterConsumed ? 1 : 0, a.FollowOwner ? 1 : 0,
                    Bits(a.FollowOffset.X), Bits(a.FollowOffset.Y), Bits(a.FollowOffset.Z),
                    a.FollowActorId,
                    a.GetPrevList().ConvertAll(x => x.Value).ToArray(), a.GroupId, Bits(a.InnerRadius),
                    a.BoundarySweep, a.SweepReady, Bits(a.PreviousCenter.X), Bits(a.PreviousCenter.Y), Bits(a.PreviousCenter.Z),
                    ExportSamples(a));
            }
            var groups = new AreaGroupSnapshotItem[_groups.Count];
            var groupIndex = 0;
            foreach (var pair in _groups)
            {
                var targets = new int[pair.Value.ClaimedTargets.Count];
                pair.Value.ClaimedTargets.CopyTo(targets);
                Array.Sort(targets);
                groups[groupIndex++] = new AreaGroupSnapshotItem(pair.Key, pair.Value.RootContextId, pair.Value.GroupKey, targets);
            }
            Array.Sort(groups, (a, b) => a.GroupId.CompareTo(b.GroupId));
            return new AreaWorldSnapshot(5, frame, _nextId, items, _nextGroupId, groups);
        }

        /// <summary>
        /// 解析并校验版本、帧和对象身份，不改变当前世界。
        /// </summary>
        internal static AreaWorldSnapshot ReadRollbackSnapshot(byte[] payload, int? frame = null)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidOperationException("Missing Area rollback payload.");
            var snapshot = MemoryPackSerializer.Deserialize<AreaWorldSnapshot>(payload);
            if (snapshot.Version < 2 || snapshot.Version > 5) throw new InvalidOperationException($"Unsupported Area snapshot version {snapshot.Version}.");
            if ((frame.HasValue && snapshot.Frame != frame.Value) || snapshot.NextId <= 0 ||
                snapshot.NextGroupId <= 0 || snapshot.Items == null)
                throw new InvalidOperationException("Invalid Area rollback frame or allocator.");
            var groupIds = new HashSet<int>();
            var groupKeys = new HashSet<AreaGroupIdentity>();
            foreach (var group in snapshot.Groups ?? Array.Empty<AreaGroupSnapshotItem>())
            {
                if (group.GroupId <= 0 || group.GroupId >= snapshot.NextGroupId || !groupIds.Add(group.GroupId) ||
                    !groupKeys.Add(new AreaGroupIdentity(group.RootContextId, group.GroupKey)))
                    throw new InvalidOperationException("Invalid or duplicate Area rollback group identity.");
            }
            var ids = new HashSet<int>();
            foreach (var item in snapshot.Items ?? Array.Empty<AreaSnapshotItem>())
            {
                if (item.Id <= 0 || item.Id >= snapshot.NextId || !ids.Add(item.Id) ||
                    item.GroupId < 0 || item.GroupId > 0 && !groupIds.Contains(item.GroupId))
                    throw new InvalidOperationException("Invalid Area rollback identity or group reference.");
            }
            return snapshot;
        }

        /// <summary>
        /// 静默恢复区域及共享资格组；完整解析和身份校验通过后才清理当前区域。
        /// 空载荷仍用于清空，不会产生 Spawn、Enter 或 Expire 通知。
        /// </summary>
        public void ImportRollback(byte[] payload)
        {
            if (payload == null || payload.Length == 0) { Clear(); return; }
            ImportState(ReadRollbackSnapshot(payload));
        }

        /// <summary>
        /// 静默替换区域状态；如提供碰撞体映射，调用方须先校验重叠和位置采样引用的完整性。
        /// </summary>
        internal void ImportState(AreaWorldSnapshot snapshot, IReadOnlyDictionary<int, int>? colliderBindings = null)
        {
            Clear();
            _nextId = snapshot.NextId;
            _nextGroupId = snapshot.NextGroupId;
            if (snapshot.Groups != null)
            {
                foreach (var item in snapshot.Groups)
                {
                    if (item.GroupId <= 0) continue;
                    var group = new AreaGroup(item.RootContextId, item.GroupKey);
                    if (item.ClaimedTargets != null)
                        foreach (var targetId in item.ClaimedTargets) if (targetId > 0) group.ClaimedTargets.Add(targetId);
                    _groups[item.GroupId] = group;
                    _groupKeys[new AreaGroupIdentity(item.RootContextId, item.GroupKey)] = item.GroupId;
                }
            }
            if (snapshot.Items == null) return;
            foreach (var item in snapshot.Items)
            {
                if (item.Id <= 0) continue;
                var a = Pool.Get();
                a.Id = new AreaId(item.Id); a.OwnerId = item.OwnerId;
                a.Center = new Vec3(Float(item.CenterX), Float(item.CenterY), Float(item.CenterZ));
                a.Radius = Float(item.Radius); a.MaxRadius = Float(item.MaxRadius); a.RadiusGrowthPerFrame = Float(item.RadiusGrowth);
                a.InnerRadius = item.InnerRadius == 0 ? 0f : Float(item.InnerRadius);
                a.ShapeKind = (OverlapShapeKind)item.ShapeKind;
                a.Forward = new Vec3(Float(item.ForwardX), Float(item.ForwardY), Float(item.ForwardZ));
                a.HalfAngleDeg = Float(item.HalfAngle); a.Width = Float(item.Width); a.Length = Float(item.Length);
                a.AnchorAtOrigin = item.AnchorAtOrigin != 0; a.LifetimeFramesLeft = item.LifetimeFramesLeft; a.LayerMask = item.LayerMask;
                a.StayIntervalFrames = item.StayIntervalFrames; a.NextStayFrame = item.NextStayFrame; a.ArmFrame = item.ArmFrame;
                a.IsArmed = item.IsArmed != 0; a.ConsumeOnFirstEnter = item.ConsumeOnFirstEnter != 0; a.EnterConsumed = item.EnterConsumed != 0;
                a.FollowOwner = item.FollowOwner != 0;
                a.FollowOffset = new Vec3(Float(item.FollowOffsetX), Float(item.FollowOffsetY), Float(item.FollowOffsetZ));
                a.FollowActorId = item.FollowActorId;
                a.GroupId = item.GroupId;
                a.BoundarySweep = item.BoundarySweep;
                a.SweepReady = item.SweepReady;
                a.PreviousCenter = new Vec3(Float(item.PreviousCenterX), Float(item.PreviousCenterY), Float(item.PreviousCenterZ));
                if (item.Samples != null)
                    foreach (var sample in item.Samples)
                        a.PreviousPositions[BindCollider(sample.ColliderId)] = new Vec3(Float(sample.X), Float(sample.Y), Float(sample.Z));
                var prev = a.GetPrevList();
                if (item.Overlaps != null) foreach (var id in item.Overlaps) if (id > 0) prev.Add(new ColliderId(BindCollider(id)));
                prev.Sort(CompareCollider);
                _active.Add(a);
            }

            int BindCollider(int id) => colliderBindings == null ? id : colliderBindings[id];
        }

        private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
        private static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);

        private static AreaSweepSample[] ExportSamples(Area area)
        {
            var samples = new AreaSweepSample[area.PreviousPositions.Count];
            var i = 0;
            foreach (var sample in area.PreviousPositions)
                samples[i++] = new AreaSweepSample(sample.Key, Bits(sample.Value.X), Bits(sample.Value.Y), Bits(sample.Value.Z));
            Array.Sort(samples, (a, b) => a.ColliderId.CompareTo(b.ColliderId));
            return samples;
        }
    }

    /// <summary>
    /// 保存单帧的区域名单、资格组及两个身份分配器，不包含通知。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaWorldSnapshot
    {
        [MemoryPackOrder(0)] public readonly int Version;
        [MemoryPackOrder(1)] public readonly int Frame;
        [MemoryPackOrder(2)] public readonly int NextId;
        [MemoryPackOrder(3)] public readonly AreaSnapshotItem[] Items;
        [MemoryPackOrder(4)] public readonly int NextGroupId;
        [MemoryPackOrder(5)] public readonly AreaGroupSnapshotItem[] Groups;
        public AreaWorldSnapshot(int version, int frame, int nextId, AreaSnapshotItem[] items, int nextGroupId = 1, AreaGroupSnapshotItem[] groups = null)
        { Version = version; Frame = frame; NextId = nextId; Items = items; NextGroupId = nextGroupId; Groups = groups; }
    }

    /// <summary>
    /// 保存单个区域的物理状态、资格和检测历史；浮点分量以原始位保存。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaSnapshotItem
    {
        [MemoryPackOrder(0)] public readonly int Id; [MemoryPackOrder(1)] public readonly int OwnerId;
        [MemoryPackOrder(2)] public readonly int CenterX; [MemoryPackOrder(3)] public readonly int CenterY; [MemoryPackOrder(4)] public readonly int CenterZ;
        [MemoryPackOrder(5)] public readonly int Radius; [MemoryPackOrder(6)] public readonly int MaxRadius; [MemoryPackOrder(7)] public readonly int RadiusGrowth;
        [MemoryPackOrder(8)] public readonly int ShapeKind; [MemoryPackOrder(9)] public readonly int ForwardX; [MemoryPackOrder(10)] public readonly int ForwardY; [MemoryPackOrder(11)] public readonly int ForwardZ;
        [MemoryPackOrder(12)] public readonly int HalfAngle; [MemoryPackOrder(13)] public readonly int Width; [MemoryPackOrder(14)] public readonly int Length;
        [MemoryPackOrder(15)] public readonly int AnchorAtOrigin; [MemoryPackOrder(16)] public readonly int LifetimeFramesLeft; [MemoryPackOrder(17)] public readonly int LayerMask;
        [MemoryPackOrder(18)] public readonly int StayIntervalFrames; [MemoryPackOrder(19)] public readonly int NextStayFrame; [MemoryPackOrder(20)] public readonly int ArmFrame;
        [MemoryPackOrder(21)] public readonly int IsArmed; [MemoryPackOrder(22)] public readonly int ConsumeOnFirstEnter; [MemoryPackOrder(23)] public readonly int EnterConsumed;
        [MemoryPackOrder(24)] public readonly int FollowOwner;
        [MemoryPackOrder(25)] public readonly int FollowOffsetX;
        [MemoryPackOrder(26)] public readonly int FollowOffsetY;
        [MemoryPackOrder(27)] public readonly int FollowOffsetZ;
        [MemoryPackOrder(28)] public readonly int[] Overlaps;
        [MemoryPackOrder(29)] public readonly int FollowActorId;
        [MemoryPackOrder(30)] public readonly int GroupId;
        [MemoryPackOrder(31)] public readonly int InnerRadius;
        [MemoryPackOrder(32)] public readonly bool BoundarySweep;
        [MemoryPackOrder(33)] public readonly bool SweepReady;
        [MemoryPackOrder(34)] public readonly int PreviousCenterX;
        [MemoryPackOrder(35)] public readonly int PreviousCenterY;
        [MemoryPackOrder(36)] public readonly int PreviousCenterZ;
        [MemoryPackOrder(37)] public readonly AreaSweepSample[] Samples;
        public AreaSnapshotItem(int id, int ownerId, int centerX, int centerY, int centerZ, int radius, int maxRadius, int radiusGrowth,
            int shapeKind, int forwardX, int forwardY, int forwardZ, int halfAngle, int width, int length, int anchorAtOrigin,
            int lifetimeFramesLeft, int layerMask, int stayIntervalFrames, int nextStayFrame, int armFrame, int isArmed,
            int consumeOnFirstEnter, int enterConsumed, int followOwner, int followOffsetX, int followOffsetY, int followOffsetZ, int followActorId, int[] overlaps, int groupId = 0, int innerRadius = 0,
            bool boundarySweep = false, bool sweepReady = false, int previousCenterX = 0, int previousCenterY = 0, int previousCenterZ = 0, AreaSweepSample[] samples = null)
        { Id=id; OwnerId=ownerId; CenterX=centerX; CenterY=centerY; CenterZ=centerZ; Radius=radius; MaxRadius=maxRadius; RadiusGrowth=radiusGrowth;
          ShapeKind=shapeKind; ForwardX=forwardX; ForwardY=forwardY; ForwardZ=forwardZ; HalfAngle=halfAngle; Width=width; Length=length;
          AnchorAtOrigin=anchorAtOrigin; LifetimeFramesLeft=lifetimeFramesLeft; LayerMask=layerMask; StayIntervalFrames=stayIntervalFrames;
          NextStayFrame=nextStayFrame; ArmFrame=armFrame; IsArmed=isArmed; ConsumeOnFirstEnter=consumeOnFirstEnter; EnterConsumed=enterConsumed;
          FollowOwner=followOwner; FollowOffsetX=followOffsetX; FollowOffsetY=followOffsetY; FollowOffsetZ=followOffsetZ; FollowActorId=followActorId; Overlaps=overlaps; GroupId=groupId; InnerRadius=innerRadius;
          BoundarySweep=boundarySweep; SweepReady=sweepReady; PreviousCenterX=previousCenterX; PreviousCenterY=previousCenterY; PreviousCenterZ=previousCenterZ; Samples=samples; }
    }

    /// <summary>
    /// 保存上一检测帧的碰撞体位置，坐标以单精度浮点原始位保存。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaSweepSample
    {
        [MemoryPackOrder(0)] public readonly int ColliderId;
        [MemoryPackOrder(1)] public readonly int X;
        [MemoryPackOrder(2)] public readonly int Y;
        [MemoryPackOrder(3)] public readonly int Z;
        public AreaSweepSample(int colliderId, int x, int y, int z)
        { ColliderId = colliderId; X = x; Y = y; Z = z; }
    }

    /// <summary>
    /// 保存共享资格组标识和已经认领的目标角色。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaGroupSnapshotItem
    {
        [MemoryPackOrder(0)] public readonly int GroupId;
        [MemoryPackOrder(1)] public readonly long RootContextId;
        [MemoryPackOrder(2)] public readonly int GroupKey;
        [MemoryPackOrder(3)] public readonly int[] ClaimedTargets;
        public AreaGroupSnapshotItem(int groupId, long rootContextId, int groupKey, int[] claimedTargets)
        { GroupId = groupId; RootContextId = rootContextId; GroupKey = groupKey; ClaimedTargets = claimedTargets; }
    }
}

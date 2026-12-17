using System;
using System.Collections.Generic;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using MemoryPack;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 实现区域世界的快照捕获、身份校验和静默恢复，不负责回放通知或推进世界。
    /// </summary>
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
                    ExportSamples(a), Bits(a.RectangleGrowth.InitialWidth), Bits(a.RectangleGrowth.InitialLength),
                    a.RectangleGrowth.DurationFrames, a.GrowthElapsedFrames,
                    sweepKey: a.SweepDefinition?.Key, sweepVersion: a.SweepDefinition?.Version ?? 0,
                    sweepPayload: a.SweepDefinition == null ? null : a.SweepDefinition.Payload.ToArray(),
                    sweepElapsedFrames: a.SweepElapsedFrames, sweepClaims: a.Sweep == null ? null : ExportSweepClaims(a));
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
            return new AreaWorldSnapshot(8, frame, _nextId, items, _nextGroupId, groups);
        }

        /// <summary>
        /// 解析并校验版本、帧和对象身份，不改变当前世界。
        /// </summary>
        internal static AreaWorldSnapshot ReadRollbackSnapshot(byte[] payload, int? frame = null)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidOperationException("Missing Area rollback payload.");
            var snapshot = MemoryPackSerializer.Deserialize<AreaWorldSnapshot>(payload);
            if (snapshot.Version < 2 || snapshot.Version > 8) throw new InvalidOperationException($"Unsupported Area snapshot version {snapshot.Version}.");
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
        /// 静默恢复区域及共享资格组；通过载荷、身份与碰撞能力校验后才清理当前区域。
        /// 空载荷仍用于清空，不会产生 Spawn、Enter 或 Expire 通知。
        /// </summary>
        public void ImportRollback(byte[] payload)
        {
            if (payload == null || payload.Length == 0) { Clear(); return; }
            ImportState(ReadRollbackSnapshot(payload));
        }

        /// <summary>
        /// 只读核对快照中的形状查询和跨帧扫掠能否在当前碰撞世界继续执行。
        /// </summary>
        internal void ValidateRollbackDependencies(in AreaWorldSnapshot snapshot)
        {
            PrepareRollbackSweeps(in snapshot);
        }

        private Dictionary<int, (AreaSweepDefinition Definition, IAreaSweep Sweep)>? PrepareRollbackSweeps(in AreaWorldSnapshot snapshot)
        {
            Dictionary<int, (AreaSweepDefinition, IAreaSweep)>? prepared = null;
            if (snapshot.Items == null) return null;
            foreach (var item in snapshot.Items)
            {
                var rejection = GetShapeRejection((OverlapShapeKind)item.ShapeKind, item.BoundarySweep);
                if (rejection != null) throw new InvalidOperationException(rejection);
                var growth = ReadRectangleGrowth(in item);
                if (!growth.IsSupported((OverlapShapeKind)item.ShapeKind, Float(item.Width), Float(item.Length), item.BoundarySweep) ||
                    item.GrowthElapsedFrames < 0 || item.GrowthElapsedFrames > growth.DurationFrames ||
                    snapshot.Version < 6 && growth.DurationFrames != 0)
                    throw new InvalidOperationException("Invalid Area rectangle growth snapshot.");
                var legacy = item.RotationYaw != 0 || item.RotationDurationFrames != 0 || item.RotationElapsedFrames != 0 || item.RotationClaims != null;
                var generic = item.SweepKey != null || item.SweepVersion != 0 || item.SweepPayload != null || item.SweepElapsedFrames != 0 || item.SweepClaims != null;
                if (legacy && snapshot.Version != 7 || generic && snapshot.Version != 8)
                    throw new InvalidOperationException("Area sweep fields do not match the snapshot version.");
                if (!legacy && !generic) continue;
                var elapsed = legacy ? item.RotationElapsedFrames : item.SweepElapsedFrames;
                if (elapsed < 0 || !item.SweepReady && elapsed != 0 || item.IsArmed == 0 && item.SweepReady ||
                    legacy && (item.RotationDurationFrames <= 0 || elapsed > item.RotationDurationFrames) ||
                    generic && (string.IsNullOrWhiteSpace(item.SweepKey) || item.SweepVersion <= 0 || item.SweepPayload == null))
                    throw new InvalidOperationException("Invalid Area sweep snapshot.");
                var lastClaim = 0;
                foreach (var claim in (legacy ? item.RotationClaims : item.SweepClaims) ?? Array.Empty<int>())
                {
                    if (claim <= lastClaim) throw new InvalidOperationException("Invalid Area rotation target claims.");
                    lastClaim = claim;
                }
                var definition = legacy ? AreaRotationSweep.ToDefinition(item.RotationYaw, item.RotationDurationFrames) :
                    new AreaSweepDefinition(item.SweepKey!, item.SweepVersion, item.SweepPayload);
                var shape = new OverlapShapeQuery((OverlapShapeKind)item.ShapeKind,
                    new Vec3(Float(item.CenterX), Float(item.CenterY), Float(item.CenterZ)),
                    new Vec3(Float(item.ForwardX), Float(item.ForwardY), Float(item.ForwardZ)), Float(item.Radius),
                    Float(item.HalfAngle), Float(item.Width), Float(item.Length), item.AnchorAtOrigin != 0, Float(item.InnerRadius));
                var sweep = PrepareSweep(definition, in shape, item.BoundarySweep, growth.DurationFrames)!;
                (prepared ??= new Dictionary<int, (AreaSweepDefinition, IAreaSweep)>()).Add(item.Id, (definition, sweep));
            }
            return prepared;
        }

        private static AreaRectangleGrowth ReadRectangleGrowth(in AreaSnapshotItem item) =>
            new AreaRectangleGrowth(Float(item.InitialWidth), Float(item.InitialLength), item.GrowthDurationFrames);

        private static int[] ExportSweepClaims(Area area)
        {
            var claims = area.SweepClaims!;
            if (claims.Count == 0) return Array.Empty<int>();
            var result = new int[claims.Count];
            claims.CopyTo(result);
            Array.Sort(result);
            return result;
        }

        /// <summary>
        /// 静默替换区域状态；如提供碰撞体映射，调用方须先校验重叠和位置采样引用的完整性。
        /// </summary>
        internal void ImportState(AreaWorldSnapshot snapshot, IReadOnlyDictionary<int, int>? colliderBindings = null)
        {
            var prepared = PrepareRollbackSweeps(in snapshot);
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
                a.RectangleGrowth = ReadRectangleGrowth(in item);
                a.GrowthElapsedFrames = item.GrowthElapsedFrames;
                if (prepared != null && prepared.TryGetValue(item.Id, out var binding))
                {
                    a.SweepDefinition = binding.Definition;
                    a.Sweep = binding.Sweep;
                    a.SweepElapsedFrames = snapshot.Version == 7 ? item.RotationElapsedFrames : item.SweepElapsedFrames;
                    a.SweepClaims ??= new HashSet<int>();
                    var claims = snapshot.Version == 7 ? item.RotationClaims : item.SweepClaims;
                    if (claims != null) a.SweepClaims.UnionWith(claims);
                }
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
        /// <summary>
        /// 区域载荷版本；当前导出为六，读取入口接受二到六。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Version;
        /// <summary>
        /// 捕获时标记的帧，用于需要对齐帧边界的调用方核对。
        /// </summary>
        [MemoryPackOrder(1)] public readonly int Frame;
        /// <summary>
        /// 下一个区域标识的分配游标，应大于所有活动区域标识。
        /// </summary>
        [MemoryPackOrder(2)] public readonly int NextId;
        /// <summary>
        /// 活动区域条目，保留捕获时的检测遍历顺序。
        /// </summary>
        [MemoryPackOrder(3)] public readonly AreaSnapshotItem[] Items;
        /// <summary>
        /// 下一个资格组标识的分配游标，应大于所有已保存的组标识。
        /// </summary>
        [MemoryPackOrder(4)] public readonly int NextGroupId;
        /// <summary>
        /// 区域共享资格组及认领历史；导出时按组标识排序。
        /// </summary>
        [MemoryPackOrder(5)] public readonly AreaGroupSnapshotItem[] Groups;
        /// <summary>
        /// 构造快照包络，保留调用方提供的条目数组；不在此处导入运行状态。
        /// </summary>
        public AreaWorldSnapshot(int version, int frame, int nextId, AreaSnapshotItem[] items, int nextGroupId = 1, AreaGroupSnapshotItem[] groups = null)
        { Version = version; Frame = frame; NextId = nextId; Items = items; NextGroupId = nextGroupId; Groups = groups; }
    }

    /// <summary>
    /// 保存单个区域的物理状态、资格和检测历史；浮点分量以原始位保存。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaSnapshotItem
    {
        /// <summary>
        /// 区域实例标识；在同一快照内唯一。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Id;
        /// <summary>
        /// 区域所属方标识。
        /// </summary>
        [MemoryPackOrder(1)] public readonly int OwnerId;
        /// <summary>
        /// 当前区域位置横轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(2)] public readonly int CenterX;
        /// <summary>
        /// 当前区域位置竖轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(3)] public readonly int CenterY;
        /// <summary>
        /// 当前区域位置纵轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(4)] public readonly int CenterZ;
        /// <summary>
        /// 当前检测半径的单精度原始位。
        /// </summary>
        [MemoryPackOrder(5)] public readonly int Radius;
        /// <summary>
        /// 配置的最大检测半径，以单精度原始位保存。
        /// </summary>
        [MemoryPackOrder(6)] public readonly int MaxRadius;
        /// <summary>
        /// 每步半径增量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(7)] public readonly int RadiusGrowth;
        /// <summary>
        /// 检测形状的枚举整数值。
        /// </summary>
        [MemoryPackOrder(8)] public readonly int ShapeKind;
        /// <summary>
        /// 检测前向横轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(9)] public readonly int ForwardX;
        /// <summary>
        /// 检测前向竖轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(10)] public readonly int ForwardY;
        /// <summary>
        /// 检测前向纵轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(11)] public readonly int ForwardZ;
        /// <summary>
        /// 扇形半张角（度）的单精度原始位。
        /// </summary>
        [MemoryPackOrder(12)] public readonly int HalfAngle;
        /// <summary>
        /// 矩形完整宽度的单精度原始位。
        /// </summary>
        [MemoryPackOrder(13)] public readonly int Width;
        /// <summary>
        /// 矩形完整长度的单精度原始位。
        /// </summary>
        [MemoryPackOrder(14)] public readonly int Length;
        /// <summary>
        /// 矩形锚定方式标记；非零表示从锚点沿前向延伸。
        /// </summary>
        [MemoryPackOrder(15)] public readonly int AnchorAtOrigin;
        /// <summary>
        /// 尚未消耗的存活步数；步进开始时非正则自然到期。
        /// </summary>
        [MemoryPackOrder(16)] public readonly int LifetimeFramesLeft;
        /// <summary>
        /// 重叠查询及扫掠采样使用的碰撞层掩码。
        /// </summary>
        [MemoryPackOrder(17)] public readonly int LayerMask;
        /// <summary>
        /// 停留通知的帧间隔；非正值禁用。
        /// </summary>
        [MemoryPackOrder(18)] public readonly int StayIntervalFrames;
        /// <summary>
        /// 下一次允许产生停留通知的帧。
        /// </summary>
        [MemoryPackOrder(19)] public readonly int NextStayFrame;
        /// <summary>
        /// 区域首次允许启用检测的帧。
        /// </summary>
        [MemoryPackOrder(20)] public readonly int ArmFrame;
        /// <summary>
        /// 当前是否已经启用检测；非零表示已启用。
        /// </summary>
        [MemoryPackOrder(21)] public readonly int IsArmed;
        /// <summary>
        /// 首次进入被接受后是否关闭进入资格；非零表示开启该规则。
        /// </summary>
        [MemoryPackOrder(22)] public readonly int ConsumeOnFirstEnter;
        /// <summary>
        /// 进入资格是否已经消费；非零时不再记录进入候选。
        /// </summary>
        [MemoryPackOrder(23)] public readonly int EnterConsumed;
        /// <summary>
        /// 是否随指定跟随角色更新区域位置；非零表示开启。
        /// </summary>
        [MemoryPackOrder(24)] public readonly int FollowOwner;
        /// <summary>
        /// 跟随偏移横轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(25)] public readonly int FollowOffsetX;
        /// <summary>
        /// 跟随偏移竖轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(26)] public readonly int FollowOffsetY;
        /// <summary>
        /// 跟随偏移纵轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(27)] public readonly int FollowOffsetZ;
        /// <summary>
        /// 上次检测记下的重叠碰撞体标识，用于恢复后的集合差分。
        /// </summary>
        [MemoryPackOrder(28)] public readonly int[] Overlaps;
        /// <summary>
        /// 跟随位置提供者应查询的角色标识，不一定等于区域所属方。
        /// </summary>
        [MemoryPackOrder(29)] public readonly int FollowActorId;
        /// <summary>
        /// 区域关联的资格组标识；零表示不加入共享认领组。
        /// </summary>
        [MemoryPackOrder(30)] public readonly int GroupId;
        /// <summary>
        /// 环形内半径的单精度原始位。
        /// </summary>
        [MemoryPackOrder(31)] public readonly int InnerRadius;
        /// <summary>
        /// 是否启用矩形完整穿越检测。
        /// </summary>
        [MemoryPackOrder(32)] public readonly bool BoundarySweep;
        /// <summary>
        /// 是否已经建立可用于下一次完整穿越检测的采样基线。
        /// </summary>
        [MemoryPackOrder(33)] public readonly bool SweepReady;
        /// <summary>
        /// 上次扫掠采样时区域位置横轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(34)] public readonly int PreviousCenterX;
        /// <summary>
        /// 上次扫掠采样时区域位置竖轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(35)] public readonly int PreviousCenterY;
        /// <summary>
        /// 上次扫掠采样时区域位置纵轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(36)] public readonly int PreviousCenterZ;
        /// <summary>
        /// 上次收集的碰撞体位置样本；导出时按碰撞体标识排序。
        /// </summary>
        [MemoryPackOrder(37)] public readonly AreaSweepSample[] Samples;

        /// <summary>
        /// 矩形外扩的初始宽度，以单精度原始位保存。
        /// </summary>
        [MemoryPackOrder(38)] public readonly int InitialWidth;
        /// <summary>
        /// 矩形外扩的初始长度，以单精度原始位保存。
        /// </summary>
        [MemoryPackOrder(39)] public readonly int InitialLength;
        /// <summary>
        /// 矩形从初始尺寸增长到最终尺寸所需的步数。
        /// </summary>
        [MemoryPackOrder(40)] public readonly int GrowthDurationFrames;
        /// <summary>
        /// 已推进的增长步数，达到总步数后保持不变。
        /// </summary>
        [MemoryPackOrder(41)] public readonly int GrowthElapsedFrames;
        /// <summary>
        /// 有符号总偏航角的浮点位表示。
        /// </summary>
        [MemoryPackOrder(42)] public readonly int RotationYaw;
        /// <summary>
        /// 旋转总步数；零代表固定朝向。
        /// </summary>
        [MemoryPackOrder(43)] public readonly int RotationDurationFrames;
        /// <summary>
        /// 上次已检测姿态的旋转进度。
        /// </summary>
        [MemoryPackOrder(44)] public readonly int RotationElapsedFrames;
        /// <summary>
        /// 本次挥动已接受的目标角色标识，按升序导出。
        /// </summary>
        [MemoryPackOrder(45)] public readonly int[]? RotationClaims;
        /// <summary>
        /// 扫掠能力标识；空值表示不启用。
        /// </summary>
        [MemoryPackOrder(46)] public readonly string? SweepKey;
        /// <summary>
        /// 能力负载版本。
        /// </summary>
        [MemoryPackOrder(47)] public readonly int SweepVersion;
        /// <summary>
        /// 能力解释的配置，是快照的一部分。
        /// </summary>
        [MemoryPackOrder(48)] public readonly byte[]? SweepPayload;
        /// <summary>
        /// 启用后完成的逻辑步数；第零步为初始姿态。
        /// </summary>
        [MemoryPackOrder(49)] public readonly int SweepElapsedFrames;
        /// <summary>
        /// 已接受角色标识的升序集合。
        /// </summary>
        [MemoryPackOrder(50)] public readonly int[]? SweepClaims;
        /// <summary>
        /// 用给定的物理值、资格和历史构造区域条目；坐标和尺寸按原始位参数保存。
        /// </summary>
        public AreaSnapshotItem(int id, int ownerId, int centerX, int centerY, int centerZ, int radius, int maxRadius, int radiusGrowth,
            int shapeKind, int forwardX, int forwardY, int forwardZ, int halfAngle, int width, int length, int anchorAtOrigin,
            int lifetimeFramesLeft, int layerMask, int stayIntervalFrames, int nextStayFrame, int armFrame, int isArmed,
            int consumeOnFirstEnter, int enterConsumed, int followOwner, int followOffsetX, int followOffsetY, int followOffsetZ, int followActorId, int[] overlaps, int groupId = 0, int innerRadius = 0,
            bool boundarySweep = false, bool sweepReady = false, int previousCenterX = 0, int previousCenterY = 0, int previousCenterZ = 0, AreaSweepSample[] samples = null,
            int initialWidth = 0, int initialLength = 0, int growthDurationFrames = 0, int growthElapsedFrames = 0,
            int rotationYaw = 0, int rotationDurationFrames = 0, int rotationElapsedFrames = 0, int[]? rotationClaims = null,
            string? sweepKey = null, int sweepVersion = 0, byte[]? sweepPayload = null, int sweepElapsedFrames = 0, int[]? sweepClaims = null)
        { Id=id; OwnerId=ownerId; CenterX=centerX; CenterY=centerY; CenterZ=centerZ; Radius=radius; MaxRadius=maxRadius; RadiusGrowth=radiusGrowth;
          ShapeKind=shapeKind; ForwardX=forwardX; ForwardY=forwardY; ForwardZ=forwardZ; HalfAngle=halfAngle; Width=width; Length=length;
          AnchorAtOrigin=anchorAtOrigin; LifetimeFramesLeft=lifetimeFramesLeft; LayerMask=layerMask; StayIntervalFrames=stayIntervalFrames;
          NextStayFrame=nextStayFrame; ArmFrame=armFrame; IsArmed=isArmed; ConsumeOnFirstEnter=consumeOnFirstEnter; EnterConsumed=enterConsumed;
          FollowOwner=followOwner; FollowOffsetX=followOffsetX; FollowOffsetY=followOffsetY; FollowOffsetZ=followOffsetZ; FollowActorId=followActorId; Overlaps=overlaps; GroupId=groupId; InnerRadius=innerRadius;
          BoundarySweep=boundarySweep; SweepReady=sweepReady; PreviousCenterX=previousCenterX; PreviousCenterY=previousCenterY; PreviousCenterZ=previousCenterZ; Samples=samples;
          InitialWidth=initialWidth; InitialLength=initialLength; GrowthDurationFrames=growthDurationFrames; GrowthElapsedFrames=growthElapsedFrames;
          RotationYaw=rotationYaw; RotationDurationFrames=rotationDurationFrames; RotationElapsedFrames=rotationElapsedFrames; RotationClaims=rotationClaims;
          SweepKey=sweepKey; SweepVersion=sweepVersion; SweepPayload=sweepPayload; SweepElapsedFrames=sweepElapsedFrames; SweepClaims=sweepClaims; }
    }

    /// <summary>
    /// 保存上一检测帧的碰撞体位置，坐标以单精度浮点原始位保存。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaSweepSample
    {
        /// <summary>
        /// 被采样的碰撞体原始标识，作为下一检测步查找上一位置的键。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int ColliderId;
        /// <summary>
        /// 采样位置横轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(1)] public readonly int X;
        /// <summary>
        /// 采样位置竖轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(2)] public readonly int Y;
        /// <summary>
        /// 采样位置纵轴分量的单精度原始位。
        /// </summary>
        [MemoryPackOrder(3)] public readonly int Z;
        /// <summary>
        /// 构造单个碰撞体样本，坐标以原始位保存，不做浮点转换。
        /// </summary>
        public AreaSweepSample(int colliderId, int x, int y, int z)
        { ColliderId = colliderId; X = x; Y = y; Z = z; }
    }

    /// <summary>
    /// 保存共享资格组标识和已经认领的目标角色。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct AreaGroupSnapshotItem
    {
        /// <summary>
        /// 区域条目引用的资格组标识；快照内必须为正且唯一。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int GroupId;
        /// <summary>
        /// 组所属的根上下文标识，与组键共同确定组的逻辑身份。
        /// </summary>
        [MemoryPackOrder(1)] public readonly long RootContextId;
        /// <summary>
        /// 同一根上下文内区分资格组的键。
        /// </summary>
        [MemoryPackOrder(2)] public readonly int GroupKey;
        /// <summary>
        /// 该组已认领的目标角色标识；导出时按标识排序，不是碰撞体标识。
        /// </summary>
        [MemoryPackOrder(3)] public readonly int[] ClaimedTargets;
        /// <summary>
        /// 构造资格组快照条目，直接保存传入的认领数组。
        /// </summary>
        public AreaGroupSnapshotItem(int groupId, long rootContextId, int groupKey, int[] claimedTargets)
        { GroupId = groupId; RootContextId = rootContextId; GroupKey = groupKey; ClaimedTargets = claimedTargets; }
    }
}

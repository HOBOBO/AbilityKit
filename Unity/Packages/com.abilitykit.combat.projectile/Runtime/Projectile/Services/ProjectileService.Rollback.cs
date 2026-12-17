using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using MemoryPack;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 通过可选回滚入口恢复服务拥有的物理状态与未来调度状态。
    /// </summary>
    public sealed partial class ProjectileService
    {
        private IProjectileSchedulePatternResolver _schedulePatternResolver;

        /// <summary>
        /// 已提交刻的区域物理状态和分配进度；不含待交付通知或活动弹体。
        /// </summary>
        public sealed class LocalAreaCut
        {
            internal readonly AreaWorldSnapshot Areas;
            internal readonly ProjectileWorldSnapshotPayload IdleProjectileState;
            internal readonly int NextScheduleId;
            internal readonly Dictionary<int, int> ActorByCollider;

            internal LocalAreaCut(AreaWorldSnapshot areas, ProjectileWorldSnapshotPayload idleProjectileState,
                int nextScheduleId, Dictionary<int, int> actorByCollider)
            {
                Areas = areas;
                IdleProjectileState = idleProjectileState;
                NextScheduleId = nextScheduleId;
                ActorByCollider = actorByCollider;
            }
        }

        /// <summary>
        /// 同刻捕获物理区域，核对业务区域名单并将物理成员绑定到调用方的稳定角色身份。
        /// </summary>
        public LocalAreaCut CaptureLocalAreaCut(FrameIndex frame,
            IReadOnlyDictionary<int, (int Owner, int LayerMask, long RootContext, int? ClaimGroup)> metadataByArea,
            IReadOnlyDictionary<int, int> actorByCollider, Predicate<int> hasActor)
        {
            ValidateLocalAreaBoundary();
            var areas = _areas.CaptureState(frame.Value);
            if (frame.Value < 0 || areas.Items.Length != metadataByArea.Count)
                throw new InvalidOperationException("区域物理名单与业务元数据不匹配。");
            var groups = areas.Groups.ToDictionary(group => group.GroupId);
            var bindings = new Dictionary<int, int>();
            foreach (var area in areas.Items)
            {
                if (!metadataByArea.TryGetValue(area.Id, out var metadata) || metadata.Owner != area.OwnerId ||
                    metadata.LayerMask != area.LayerMask || !hasActor(metadata.Owner) ||
                    (area.FollowOwner != 0 && !hasActor(area.FollowActorId)))
                    throw new InvalidOperationException("区域物理身份或跟随角色未覆盖。");
                if (metadata.ClaimGroup.HasValue != (area.GroupId != 0) ||
                    (metadata.ClaimGroup.HasValue && (!groups.TryGetValue(area.GroupId, out var group) ||
                        group.GroupKey != metadata.ClaimGroup.Value || group.RootContextId != metadata.RootContext)))
                    throw new InvalidOperationException("区域物理认领组与业务元数据不匹配。");
                foreach (var collider in area.Overlaps) Bind(collider);
                foreach (var sample in area.Samples) Bind(sample.ColliderId);
            }
            foreach (var group in areas.Groups)
                foreach (var actor in group.ClaimedTargets)
                    if (!hasActor(actor)) throw new InvalidOperationException("区域认领角色未覆盖。");
            return new LocalAreaCut(areas, _world.CaptureState(frame), _nextScheduleId, bindings);

            void Bind(int collider)
            {
                if (!actorByCollider.TryGetValue(collider, out var actor) || !hasActor(actor))
                    throw new InvalidOperationException("区域物理成员没有稳定身份。");
                bindings[collider] = actor;
            }
        }

        /// <summary>
        /// 在满足区域碰撞能力要求的空候选中，按候选自己的碰撞体 ID 恢复成员，不重新触发区域通知。
        /// </summary>
        public void RestoreLocalAreaCut(FrameIndex frame, LocalAreaCut cut, IReadOnlyDictionary<int, int> colliderByActor)
        {
            ValidateLocalAreaBoundary();
            if (cut == null || cut.Areas.Frame != frame.Value || !_areas.IsUnused || _nextScheduleId != 1)
                throw new InvalidOperationException("区域截面与候选刻或服务生命周期不匹配。");
            var bindings = new Dictionary<int, int>(cut.ActorByCollider.Count);
            var targets = new HashSet<int>();
            foreach (var entry in cut.ActorByCollider)
            {
                if (!colliderByActor.TryGetValue(entry.Value, out var target) || target <= 0 || !targets.Add(target))
                    throw new InvalidOperationException("候选缺少区域成员的唯一物理绑定。");
                bindings.Add(entry.Key, target);
            }
            _areas.ImportState(cut.Areas, bindings);
            _world.ImportState(in cut.IdleProjectileState, exactLocalLifetime: true);
            _nextScheduleId = cut.NextScheduleId;
        }

        private void ValidateLocalAreaBoundary()
        {
            if (ActiveCount != 0 || _schedules.Count != 0 || PendingNotificationCount != 0)
                throw new InvalidOperationException("区域截面不覆盖活动弹体、未来发射或未消费的物理通知。");
        }

        /// <summary>
        /// 无发射任务的零枚或单枚直线弹体截面；保留精确的弹体与过滤器分配进度。
        /// </summary>
        public sealed class LocalFlightCut
        {
            internal readonly ProjectileWorldSnapshotPayload State;

            internal readonly bool FirstHit;

            internal LocalFlightCut(in ProjectileWorldSnapshotPayload state, bool firstHit)
            {
                State = state;
                FirstHit = firstHit;
            }

            /// <summary>
            /// 空截面没有弹体 ID；该事实独立于发射输入是否终结。
            /// </summary>
            public ProjectileId? ActiveId => State.Items.Length == 0 ? (ProjectileId?)null : new ProjectileId(State.Items[0].Id);
            /// <summary>
            /// 截面中活动弹体的所属方标识；空截面返回零。
            /// </summary>
            public int OwnerId => ActiveId.HasValue ? State.Items[0].OwnerId : 0;
            /// <summary>
            /// 截面中活动弹体的模板标识；空截面返回零。
            /// </summary>
            public int TemplateId => ActiveId.HasValue ? State.Items[0].TemplateId : 0;
            /// <summary>
            /// 捕获时剩余的存活帧数；空截面返回零。
            /// </summary>
            public int LifetimeFramesLeft => ActiveId.HasValue ? State.Items[0].LifetimeFramesLeft : 0;
            /// <summary>
            /// 捕获时剩余距离预算的定点原始整数；空截面返回零。
            /// </summary>
            public long DistanceLeftRaw => ActiveId.HasValue ? State.Items[0].DistanceLeftRaw : 0;
            /// <summary>
            /// 活动弹体是否使用非默认过滤器键；为真时恢复需要调用方提供过滤器实例。
            /// </summary>
            public bool RequiresFilter => ActiveId.HasValue && State.Items[0].HitFilterKey != 0;
        }

        /// <summary>
        /// 在通知已消费的帧末采集弹体物理状态。调用者负责保证指定碰撞层在两个世界均无碰撞体，
        /// 并独立覆盖玩法对象名单、发射来源、世界时钟及其它领域状态。零掩码不表示禁用碰撞。
        /// </summary>
        public LocalFlightCut CaptureLocalFlightCut(FrameIndex frame, int isolatedCollisionMask,
            Predicate<IProjectileHitFilter>? validateFilter = null, int ownerColliderId = 0) =>
            CaptureLocalStraightFlight(frame, isolatedCollisionMask, validateFilter, ownerColliderId, firstHit: false);

        /// <summary>
        /// 在帧末捕获尚未命中、首次命中即退出的单枚直线弹体，或通知已消费后的空截面。
        /// 调用方负责校验两边的目标碰撞绑定、玩法依赖及输出隔离；截面不携带命中通知。
        /// </summary>
        public LocalFlightCut CaptureLocalFirstHitFlightCut(FrameIndex frame, int collisionMask,
            Predicate<IProjectileHitFilter>? validateFilter = null, int ownerColliderId = 0) =>
            CaptureLocalStraightFlight(frame, collisionMask, validateFilter, ownerColliderId, firstHit: true);

        private LocalFlightCut CaptureLocalStraightFlight(FrameIndex frame, int collisionMask,
            Predicate<IProjectileHitFilter>? validateFilter, int ownerColliderId, bool firstHit)
        {
            ValidateLocalFlightBoundary();
            var state = _world.CaptureState(frame, validateFilter ?? RejectCustomLocalFilter);
            ValidateLocalFlightState(in state, frame, collisionMask, ownerColliderId);
            return new LocalFlightCut(in state, firstHit);
        }

        /// <summary>
        /// 将匹配帧的截面静默导入空候选服务；不调用发射入口，不产生出生或退出通知。
        /// </summary>
        public void RestoreLocalFlightCut(FrameIndex frame, LocalFlightCut cut, int isolatedCollisionMask,
            IProjectileHitFilter? reboundFilter = null, int ownerColliderId = 0) =>
            RestoreLocalStraightFlight(frame, cut, isolatedCollisionMask, reboundFilter, ownerColliderId, firstHit: false);

        /// <summary>
        /// 将首次命中截面静默装入空候选。仅由后续正式物理 Tick 计算命中，不补发历史通知。
        /// </summary>
        public void RestoreLocalFirstHitFlightCut(FrameIndex frame, LocalFlightCut cut, int collisionMask,
            IProjectileHitFilter? reboundFilter = null, int ownerColliderId = 0) =>
            RestoreLocalStraightFlight(frame, cut, collisionMask, reboundFilter, ownerColliderId, firstHit: true);

        private void RestoreLocalStraightFlight(FrameIndex frame, LocalFlightCut cut, int isolatedCollisionMask,
            IProjectileHitFilter? reboundFilter, int ownerColliderId, bool firstHit)
        {
            if (cut == null) throw new ArgumentNullException(nameof(cut));
            ValidateLocalFlightBoundary();
            if (cut.FirstHit != firstHit) throw new InvalidOperationException("飞行截面与恢复模式不一致。");
            if (ActiveCount != 0) throw new InvalidOperationException("只允许将弹体截面导入空候选服务。");
            ValidateLocalFlightState(in cut.State, frame, isolatedCollisionMask, ownerColliderId);
            if (cut.RequiresFilter != (reboundFilter != null))
                throw new InvalidOperationException("Local flight requires its world-local filter binding.");
            _world.ImportState(in cut.State, reboundFilter, exactLocalLifetime: true);
        }

        private static bool RejectCustomLocalFilter(IProjectileHitFilter filter) => false;

        private void ValidateLocalFlightBoundary()
        {
            if (_schedules.Count != 0 || _nextScheduleId != 1 || !_areas.IsUnused || PendingNotificationCount != 0 || ActiveCount > 1)
                throw new InvalidOperationException($"本地弹体截面不覆盖调度、区域、待消费通知或多枚弹体：" +
                    $"调度={_schedules.Count}，下个调度={_nextScheduleId}，区域未使用={_areas.IsUnused}，" +
                    $"待消费通知={PendingNotificationCount}，弹体={ActiveCount}。");
        }

        private static void ValidateLocalFlightState(in ProjectileWorldSnapshotPayload state, FrameIndex frame, int isolatedCollisionMask,
            int ownerColliderId)
        {
            if (frame.Value < 0 || isolatedCollisionMask == 0 || (isolatedCollisionMask & (isolatedCollisionMask - 1)) != 0)
                throw new InvalidOperationException("本地弹体截面必须明确指定单一碰撞层。");
            ProjectileWorld.ValidateState(in state, frame);
            if (state.Items.Length == 0) return;
            var flight = state.Items[0];
            if (state.Items.Length != 1 || flight.OwnerId <= 0 || flight.LauncherActorId != 0 ||
                flight.SpawnFrame < 0 || flight.SpawnFrame > frame.Value || flight.CollisionLayerMask != isolatedCollisionMask ||
                flight.RootActorId != flight.OwnerId || flight.IgnoreCollider != ownerColliderId ||
                flight.HitPolicyKind != ProjectileHitPolicyKind.ExitOnHit ||
                flight.TotalHitCount != 0 || flight.HitActorIds.Length != 0 || flight.ReturnHitActorIds.Length != 0 ||
                flight.TrackingTargetActorId != 0 || flight.TrackingArcHeightRaw != 0 || flight.TrackingArcBaseHeightRaw != 0 ||
                flight.TrackingArcHeightPerUnitRaw != 0 || flight.BounceSearchRadiusRaw != 0 || flight.ReturnAfterFrames > 0 ||
                flight.IsReturning != 0 || flight.IsSuspended != 0 || flight.MaxDistanceResponse != ProjectileMaxDistanceResponse.Exit ||
                flight.LifetimeFramesLeft < 0 || flight.LifetimeFramesLeft == int.MaxValue || flight.DistanceLeftRaw <= 0 ||
                flight.SpeedRaw <= 0)
                throw new InvalidOperationException("弹体不符合尚未命中、有限寿命、无派生直线飞行的截面范围。");
        }

        /// <summary>
        /// 导出完整物理及未来发射状态；不执行策略取样，不复制世界随机流。
        /// 活动自定义策略缺少数据描述或解析依赖时明确拒绝捕获。
        /// </summary>
        public byte[] ExportRollback(FrameIndex frame)
        {
            var filters = new List<ProjectileScheduleFilterSnapshot>();
            var filterInstances = new List<IProjectileHitFilter>();
            var schedules = new ProjectileScheduleSnapshot[_schedules.Count];
            for (var i = 0; i < schedules.Length; i++)
            {
                var s = _schedules[i];
                if (s.BaseSpawn.HitPolicy != null)
                    throw new InvalidOperationException("Scheduled explicit hit policy instances have no rollback descriptor; use kind/param.");
                var pattern = ProjectileSchedulePatternCodec.Capture((object)s.PatternProvider ?? s.Pattern);
                ValidatePattern(in pattern, s.PatternProvider != null, in s.BaseSpawn);
                var filterIndex = -1;
                var filter = s.BaseSpawn.HitFilter;
                if (filter != null && !ReferenceEquals(filter, DefaultProjectileHitFilter.Instance) || filter == null && s.BaseSpawn.HitFilterKey > 0)
                {
                    var key = s.BaseSpawn.HitFilterKey;
                    if (key == 0) key = _world.FindRollbackHitFilterKey(filter);
                    if (filter == null && key > 0) filter = _world.FindRollbackHitFilter(key);
                    for (var j = 0; j < filters.Count; j++)
                        if (key > 0 && filters[j].Key == key || filter != null && ReferenceEquals(filterInstances[j], filter))
                        { filterIndex = j; break; }
                    if (filterIndex < 0)
                    {
                        var data = (filter as IProjectileHitFilterSnapshotSource)?.CaptureSnapshot();
                        _world.ValidateScheduleHitFilter(key, data);
                        filterIndex = filters.Count;
                        filters.Add(new ProjectileScheduleFilterSnapshot { Key = key, Data = data });
                        filterInstances.Add(filter);
                    }
                }
                schedules[i] = new ProjectileScheduleSnapshot {
                    Id = s.Id.Value, NextFrame = s.NextFrame, IntervalFrames = s.IntervalFrames,
                    Remaining = s.Remaining, IsProvider = s.PatternProvider != null, Pattern = pattern,
                    BaseSpawn = new ProjectileScheduledSpawnSnapshot(in s.BaseSpawn), FilterIndex = filterIndex
                };
            }
            var payload = MemoryPackSerializer.Serialize(new ProjectileServiceRollbackPayload(
                2, _world.ExportRollback(frame), _areas.ExportRollback(frame.Value), _nextScheduleId,
                schedules, filters.ToArray()));
            ReadRollbackSnapshot(frame, payload);
            return payload;
        }

        internal static ProjectileServiceRollbackPayload ReadRollbackSnapshot(FrameIndex frame, byte[] payload) =>
            ReadRollbackSnapshot(frame, payload, out _, out _);

        private static ProjectileServiceRollbackPayload ReadRollbackSnapshot(FrameIndex frame, byte[] payload,
            out ProjectileWorldSnapshotPayload physical, out AreaWorldSnapshot areas)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidOperationException("Missing projectile service rollback payload.");
            var snapshot = MemoryPackSerializer.Deserialize<ProjectileServiceRollbackPayload>(payload);
            if (snapshot.Version != 2)
                throw new InvalidOperationException($"Unsupported projectile service snapshot version {snapshot.Version}; rebuild checkpoint.");
            physical = ProjectileWorld.ReadRollbackSnapshot(snapshot.Projectiles, frame);
            areas = AreaWorld.ReadRollbackSnapshot(snapshot.Areas, frame.Value);
            if (snapshot.NextScheduleId <= 0 || snapshot.Schedules == null || snapshot.Filters == null)
                throw new InvalidOperationException("Missing schedule roster or allocator.");
            var ids = new HashSet<int>();
            var filterKeys = new HashSet<int>();
            foreach (var filter in snapshot.Filters)
            {
                if (filter.Key < 0 || filter.Key > 0 && !filterKeys.Add(filter.Key) ||
                    filter.Key == 0 && (filter.Data == null || filter.Data.Length == 0))
                    throw new InvalidOperationException("Invalid schedule filter descriptor.");
                foreach (var p in physical.Items)
                    if (filter.Key > 0 && p.HitFilterKey == filter.Key &&
                        !(p.HitFilterSnapshot ?? Array.Empty<byte>()).SequenceEqual(filter.Data ?? Array.Empty<byte>()))
                        throw new InvalidOperationException("Schedule and physical projectile disagree on a shared filter.");
            }
            foreach (var s in snapshot.Schedules)
            {
                if (s.Id <= 0 || s.Id >= snapshot.NextScheduleId || !ids.Add(s.Id) || s.IntervalFrames < 0 ||
                    s.FilterIndex < -1 || s.FilterIndex >= snapshot.Filters.Length)
                    throw new InvalidOperationException("Invalid schedule identity, cursor or filter reference.");
                ProjectileSchedulePatternCodec.Validate(in s.Pattern, s.IsProvider);
                s.BaseSpawn.Validate();
                ProjectileHitPolicyFactory.ValidateRegisteredKind(s.BaseSpawn.HitPolicyKind);
                if (!Enum.IsDefined(typeof(ProjectileHitIdentityPolicy), s.BaseSpawn.HitIdentityPolicy) ||
                    !Enum.IsDefined(typeof(ProjectileMaxDistanceResponse), s.BaseSpawn.MaxDistanceResponse))
                    throw new InvalidOperationException("Invalid schedule spawn policy.");
            }
            return snapshot;
        }

        private void ValidatePattern(in ProjectileSchedulePatternSnapshot pattern, bool isProvider, in ProjectileSpawnParams baseSpawn)
        {
            ProjectileSchedulePatternCodec.Validate(in pattern, isProvider);
            if (ProjectileSchedulePatternCodec.IsBuiltIn(pattern.Kind)) return;
            if (_schedulePatternResolver == null)
                throw new InvalidOperationException("Scheduled projectile strategy requires its rollback resolver.");
            _schedulePatternResolver.Validate(in pattern, isProvider, in baseSpawn);
        }

        void IRollbackStatePreflightProvider.ValidateImport(FrameIndex frame, byte[] payload)
        {
            var snapshot = ReadRollbackSnapshot(frame, payload, out var physical, out var areas);
            ValidateDependencies(in snapshot, in physical, in areas);
        }

        private void ValidateDependencies(in ProjectileServiceRollbackPayload snapshot, in ProjectileWorldSnapshotPayload physical,
            in AreaWorldSnapshot areas)
        {
            _areas.ValidateRollbackDependencies(in areas);
            _world.ValidateRollbackDependencies(in physical);
            foreach (var s in snapshot.Schedules)
            {
                var baseSpawn = s.BaseSpawn.Restore(null, 0);
                ValidatePattern(in s.Pattern, s.IsProvider, in baseSpawn);
                _world.ValidateScheduleHitIdentity(s.BaseSpawn.HitIdentityPolicy);
            }
            foreach (var filter in snapshot.Filters)
                _world.ValidateScheduleHitFilter(filter.Key, filter.Data);
        }

        /// <summary>
        /// 静默替换物理及任务名单、顺序、游标和分配器；恢复过程不发射或重放通知。
        /// 解析、碰撞能力校验、策略构造与过滤器重绑在写入服务前完成；不提供跨 Provider 事务。
        /// 空载荷维持清空语义；非空载荷只接受具备任务状态的版本 2。
        /// </summary>
        public void ImportRollback(FrameIndex frame, byte[] payload)
        {
            if (payload == null || payload.Length == 0)
            {
                _world.ImportRollback(frame, payload);
                _areas.ImportRollback(payload);
                _schedules.Clear();
                _nextScheduleId = 1;
            }
            else
            {
                var snapshot = ReadRollbackSnapshot(frame, payload, out var physical, out var areas);
                ValidateDependencies(in snapshot, in physical, in areas);
                var restored = new ScheduledEmit[snapshot.Schedules.Length];
                /*
                 * 策略先准备，禁止通过 GetPattern 或 Build 猜回任务。
                 * 外部构造失败沿既有恢复失败门禁处理，不承诺跨 Provider 事务。
                 */
                for (var i = 0; i < restored.Length; i++)
                {
                    var s = snapshot.Schedules[i];
                    var pattern = !s.IsProvider ? (ProjectileSchedulePatternCodec.IsBuiltIn(s.Pattern.Kind)
                        ? ProjectileSchedulePatternCodec.Restore(in s.Pattern)
                        : _schedulePatternResolver.RestorePattern(in s.Pattern)) : null;
                    var provider = s.IsProvider ? _schedulePatternResolver.RestoreProvider(in s.Pattern) : null;
                    if (pattern == null && provider == null)
                        throw new InvalidOperationException("Schedule pattern resolver returned no strategy.");
                    restored[i] = new ScheduledEmit(new ProjectileScheduleId(s.Id), pattern, provider,
                        default, s.NextFrame, s.IntervalFrames, s.Remaining);
                }
                var preparedPhysical = _world.PrepareRollbackState(in physical);
                var filters = new IProjectileHitFilter[snapshot.Filters.Length];
                var replaceBindings = new bool[filters.Length];
                for (var i = 0; i < filters.Length; i++)
                {
                    var descriptor = snapshot.Filters[i];
                    filters[i] = _world.PrepareScheduleHitFilter(descriptor.Key, descriptor.Data, in preparedPhysical,
                        out replaceBindings[i]);
                }
                for (var i = 0; i < restored.Length; i++)
                {
                    var s = snapshot.Schedules[i];
                    restored[i].BaseSpawn = s.BaseSpawn.Restore(s.FilterIndex < 0 ? null : filters[s.FilterIndex],
                        s.FilterIndex < 0 ? 0 : snapshot.Filters[s.FilterIndex].Key);
                }
                _world.CommitRollbackState(in preparedPhysical);
                _areas.ImportState(areas);
                for (var i = 0; i < filters.Length; i++)
                    if (replaceBindings[i]) _world.CommitScheduleHitFilterBinding(snapshot.Filters[i].Key, filters[i]);
                _schedules.Clear();
                _schedules.AddRange(restored);
                _nextScheduleId = snapshot.NextScheduleId;
            }
            _spawnEvents.Clear(); _hitEvents.Clear(); _exitEvents.Clear(); _arrivalEvents.Clear(); _tickEvents.Clear();
            _areaSpawnEvents.Clear(); _areaEnterEvents.Clear(); _areaStayEvents.Clear();
            _areaExitEvents.Clear(); _areaExpireEvents.Clear();
        }
    }

    /// <summary>
    /// 服务版本 2 的完整状态包络，不承载历史玩法通知。
    /// </summary>
    [MemoryPackable]
    internal partial struct ProjectileServiceRollbackPayload
    {
        public int Version;
        public byte[] Projectiles;
        public byte[] Areas;
        public int NextScheduleId;
        public ProjectileScheduleSnapshot[] Schedules;
        public ProjectileScheduleFilterSnapshot[] Filters;
        public ProjectileServiceRollbackPayload(int version, byte[] projectiles, byte[] areas)
            : this(version, projectiles, areas, 1, Array.Empty<ProjectileScheduleSnapshot>(), Array.Empty<ProjectileScheduleFilterSnapshot>()) { }

        [MemoryPackConstructor]
        public ProjectileServiceRollbackPayload(int version, byte[] projectiles, byte[] areas,
            int nextScheduleId, ProjectileScheduleSnapshot[] schedules, ProjectileScheduleFilterSnapshot[] filters)
        {
            Version = version; Projectiles = projectiles; Areas = areas; NextScheduleId = nextScheduleId;
            Schedules = schedules;
            Filters = filters;
        }
    }

    /// <summary>
    /// 保留原列表顺序的未来发射任务数据，包括策略描述、冻结参数及游标。
    /// </summary>
    [MemoryPackable]
    internal partial struct ProjectileScheduleSnapshot
    {
        public int Id;
        public int NextFrame;
        public int IntervalFrames;
        public int Remaining;
        public bool IsProvider;
        public ProjectileSchedulePatternSnapshot Pattern;
        public ProjectileScheduledSpawnSnapshot BaseSpawn;
        public int FilterIndex;
    }

    /// <summary>
    /// 任务共享的过滤器数据；尚未首次发射时可以没有已分配物理键。
    /// </summary>
    [MemoryPackable]
    internal partial struct ProjectileScheduleFilterSnapshot
    {
        public int Key;
        public byte[] Data;
    }
}

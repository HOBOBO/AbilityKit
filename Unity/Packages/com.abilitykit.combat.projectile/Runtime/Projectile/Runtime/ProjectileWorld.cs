using MemoryPack;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Pooling;
using AbilityKit.Core.Mathematics;
using AbilityKit.Deterministic;
using AbilityKit.Ability.World.Services;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 提供返程阶段所需的角色当前位置；世界先查直接发射者，再尝试根发射者。
    /// </summary>
    public interface IProjectileReturnTargetProvider : IService
    {
        /// <summary>
        /// 尝试查询给定候选角色的世界位置，不可用时返回假。
        /// </summary>
        bool TryGetReturnTargetPosition(int launcherActorId, out Vec3 position);
    }

    /// <summary>
    /// 为追踪弹体提供当前目标位置，支持每帧重新计算朝向。
    /// </summary>
    public interface IProjectileTrackingTargetProvider : IService
    {
        /// <summary>
        /// 尝试查询追踪角色的位置；返回假时追踪弹体会退出。
        /// </summary>
        bool TryGetTrackingTargetPosition(int targetActorId, out Vec3 position);
    }

    /// <summary>
    /// 将碰撞体标识解析为角色标识，用于多个碰撞体之间的角色级去重。
    /// </summary>
    public interface IProjectileActorIdentityProvider : IService
    {
        /// <summary>
        /// 尝试解析碰撞体所属角色；去重只使用成功解析的正角色标识。
        /// </summary>
        bool TryResolveActorId(ColliderId collider, out int actorId);
    }

    /// <summary>
    /// 组合弹射目标查询与身份解析，为命中后的改向提供确定性选目标逻辑。
    /// </summary>
    public interface IProjectileBounceTargetProvider : IProjectileTrackingTargetProvider, IProjectileActorIdentityProvider
    {
        /// <summary>
        /// 选择满足所属方与队伍规则、且不在已命中历史中的下一个目标。
        /// 同优先级候选必须使用稳定规则决胜，例如按角色标识排序。
        /// </summary>
        bool TrySelectNextTarget(int ownerId, int hitActorId, in Vec3 projectilePosition, IReadOnlyList<int> hitActorIds,
            float searchRadius, out int targetActorId, out Vec3 targetPosition);
    }

    /// <summary>
    /// 管理投射物的生成、定点推进、事件收集和回滚状态；帧号与步长由调用方提供。
    /// </summary>
    public sealed partial class ProjectileWorld
    {
        /// <summary>
        /// 按引用比较过滤器实例，防止不同实例因值相等而共用注册键。
        /// </summary>
        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();
            public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
        }

        private static readonly ObjectPool<Projectile> Pool = Pools.GetPool(
            key: "Projectile",
            createFunc: () => new Projectile(),
            defaultCapacity: 0,
            maxSize: 4096);

        /*
         * 穿透或跳过候选后，从接触点沿当前方向额外前进千分之一，避免从同一接触点重查。
         */
        private static readonly Fixed64 EpsilonAdvance = Fixed64.FromRatio(1, 1000);

        private readonly ProjectileCollisionQueries _collisionQueries;
        private readonly List<Projectile> _active = new List<Projectile>(128);
        /*
         * 过滤器实例可能引用世界，不直接进入二进制快照；注册键用于恢复时关联过滤器，支持快照的过滤器可另外导出恢复数据。
         */
        private readonly Dictionary<int, IProjectileHitFilter> _hitFilters = new Dictionary<int, IProjectileHitFilter>();
        private readonly Dictionary<IProjectileHitFilter, int> _hitFilterKeys =
            new Dictionary<IProjectileHitFilter, int>(ReferenceComparer<IProjectileHitFilter>.Instance);
        private IProjectileReturnTargetProvider _returnTargetProvider;
        private IProjectileTrackingTargetProvider _trackingTargetProvider;
        private IProjectileBounceTargetProvider _bounceTargetProvider;
        private IProjectileActorIdentityProvider _actorIdentityProvider;
        private IProjectileHitFilterResolver _hitFilterResolver;

        private int _nextId = 1;
        private int _nextHitFilterKey = 1;

        /// <summary>
        /// 使用指定碰撞世界创建空的投射物运行时。
        /// </summary>
        public ProjectileWorld(ICollisionWorld collision)
        {
            _collisionQueries = new ProjectileCollisionQueries(collision);
        }

        /// <summary>
        /// 设置返程位置提供者，供世界查询发射者及其根角色。
        /// </summary>
        public void SetReturnTargetProvider(IProjectileReturnTargetProvider provider)
        {
            _returnTargetProvider = provider;
        }

        /// <summary>
        /// 设置追踪位置提供者，供生成和后续推进读取目标位置。
        /// </summary>
        public void SetTrackingTargetProvider(IProjectileTrackingTargetProvider provider)
        {
            _trackingTargetProvider = provider;
        }

        /// <summary>
        /// 设置弹射提供者并同步设置角色身份来源；尚无追踪提供者时兼用该实例。
        /// </summary>
        public void SetBounceTargetProvider(IProjectileBounceTargetProvider provider)
        {
            _bounceTargetProvider = provider;
            _actorIdentityProvider = provider;
            /*
             * 弹射选出的角色在后续帧仍需查询位置；已有追踪提供者时不覆盖它。
             */
            if (provider != null && _trackingTargetProvider == null)
                _trackingTargetProvider = provider;
        }

        /// <summary>
        /// 设置角色去重使用的身份解析来源，不替换弹射或追踪提供者。
        /// </summary>
        public void SetActorIdentityProvider(IProjectileActorIdentityProvider provider) => _actorIdentityProvider = provider;

        private void ValidateHitIdentity(ProjectileHitIdentityPolicy policy)
        {
            if (policy != ProjectileHitIdentityPolicy.Collider && policy != ProjectileHitIdentityPolicy.OncePerActor && policy != ProjectileHitIdentityPolicy.OncePerActorPerLeg)
                throw new ArgumentOutOfRangeException(nameof(policy));
            if (policy != ProjectileHitIdentityPolicy.Collider && _actorIdentityProvider == null)
                throw new InvalidOperationException("OncePerActor requires an actor identity provider.");
        }

        /// <summary>
        /// 设置过滤器恢复解析器。无专用快照时优先复用世界内已注册的实例；有专用快照时使用支持快照的解析器重建。
        /// </summary>
        public void SetHitFilterResolver(IProjectileHitFilterResolver resolver)
        {
            _hitFilterResolver = resolver;
        }

        /// <summary>
        /// 当前活动弹体数量，包含暂停中的弹体。
        /// </summary>
        public int ActiveCount => _active.Count;

        /// <summary>
        /// 校验并绑定命中行为，将运动输入转换为定点状态，再加入活动列表；这里不记录生成通知。
        /// </summary>
        /// <returns>新分配的投射物标识。</returns>
        public ProjectileId Spawn(in ProjectileSpawnParams p)
        {
            ValidateHitIdentity(p.HitIdentityPolicy);
            if (p.MaxDistanceResponse != ProjectileMaxDistanceResponse.Exit &&
                p.MaxDistanceResponse != ProjectileMaxDistanceResponse.SuspendAtDestination &&
                p.MaxDistanceResponse != ProjectileMaxDistanceResponse.ReturnToSource)
                throw new ArgumentOutOfRangeException(nameof(p.MaxDistanceResponse));
            if (p.MaxDistanceResponse != ProjectileMaxDistanceResponse.Exit &&
                (!(p.MaxDistance > 0) || float.IsInfinity(p.MaxDistance)))
                throw new ArgumentOutOfRangeException(nameof(p.MaxDistance));
            if (p.MaxDistanceResponse == ProjectileMaxDistanceResponse.ReturnToSource && p.ReturnAfterFrames > 0)
                throw new ArgumentException("Timed and distance return are mutually exclusive.");
            /*
             * 先解析策略并绑定过滤器，再从池中取得弹体；配置或扩展解析失败时无需回收尚未登记的对象。
             */
            var hitPolicy = p.HitPolicy ?? ProjectileHitPolicyFactory.Create(p.HitPolicyKind, p.HitPolicyParam);
            var hitFilter = p.HitFilter;
            var hitFilterKey = p.HitFilterKey;
            if (hitFilter == null && hitFilterKey > 0)
                hitFilter = ResolveHitFilter(hitFilterKey);
            hitFilter = hitFilter ?? DefaultProjectileHitFilter.Instance;
            hitFilterKey = BindHitFilter(hitFilter, hitFilterKey);
            var proj = Pool.Get();
            proj.Id = new ProjectileId(_nextId++);
            proj.OwnerId = p.OwnerId;
            proj.TemplateId = p.TemplateId;
            proj.LauncherActorId = p.LauncherActorId;
            proj.RootActorId = p.RootActorId;
            proj.SpawnFrame = p.SpawnFrame;
            proj.Position = p.Position.ToFixed();
            proj.SpawnPosition = proj.Position;
            proj.Direction = p.Direction.ToFixed();
            proj.Speed = p.Speed.ToFixed();
            proj.DistanceTravelled = Fixed64.Zero;
            proj.TrackingTargetActorId = p.TrackingTargetActorId;
            proj.TrackingArcHeightPerUnit = p.TrackingArcHeightPerUnit.ToFixed();
            proj.TrackingArcBaseHeight = p.TrackingArcHeight.ToFixed();
            proj.TrackingArcHeight = proj.TrackingArcBaseHeight;
            proj.TrackingArcElapsed = Fixed64.Zero;
            proj.TrackingArcStartY = proj.Position.Y;
            proj.TrackingArcEndY = proj.Position.Y;
            proj.BounceSearchRadius = p.BounceSearchRadius.ToFixed();
            proj.TrackingArcDuration = p.TrackingArcDurationSeconds.ToFixed();
            proj.TrackingArcDurationConfigured = p.TrackingArcDurationSeconds > 0f;
            if (proj.TrackingTargetActorId > 0 && _trackingTargetProvider != null &&
                _trackingTargetProvider.TryGetTrackingTargetPosition(proj.TrackingTargetActorId, out var arcTarget))
            {
                var planar = new FixedVec3(
                    arcTarget.X.ToFixed() - proj.Position.X,
                    Fixed64.Zero,
                    arcTarget.Z.ToFixed() - proj.Position.Z);
                proj.TrackingArcEndY = arcTarget.Y.ToFixed();
                proj.TrackingArcHeight = proj.TrackingArcBaseHeight + planar.Magnitude * proj.TrackingArcHeightPerUnit;
                if (!proj.TrackingArcDurationConfigured && proj.TrackingArcDuration <= Fixed64.Zero && proj.Speed > Fixed64.Zero)
                    proj.TrackingArcDuration = planar.Magnitude / proj.Speed;
            }
            proj.ReturnAfterFrames = p.ReturnAfterFrames;
            proj.ReturnSpeed = p.ReturnSpeed.ToFixed();
            proj.ReturnStopDistance = p.ReturnStopDistance.ToFixed();
            proj.IsReturning = false;
            proj.LifetimeFramesLeft = p.LifetimeFrames > 0 ? p.LifetimeFrames : int.MaxValue;
            proj.DistanceLeft = p.MaxDistance.ToFixed();
            proj.CollisionLayerMask = p.CollisionLayerMask;
            proj.IgnoreCollider = p.IgnoreCollider;
            proj.CollisionHalfExtents = p.CollisionHalfExtents.ToFixed();
            proj.HitPolicyKind = p.HitPolicyKind;
            proj.HitPolicyParam = p.HitPolicyParam;
            proj.HitPolicy = hitPolicy;
            proj.HitsRemaining = p.HitsRemaining;
            /*
             * 默认弹射策略以配置的不同目标数为预算；当输入仍是历史默认值一时，用该配置替换剩余命中数。
             */
            if (p.HitPolicy == null && p.HitPolicyKind == ProjectileHitPolicyKind.Bounce &&
                p.HitPolicyParam > 0 && p.HitsRemaining == 1)
                proj.HitsRemaining = p.HitPolicyParam;
            proj.TickIntervalFrames = p.TickIntervalFrames;
            proj.NextTickFrame = 0;
            proj.HitFilter = hitFilter;
            proj.HitFilterKey = hitFilterKey;
            proj.HitCooldownFrames = p.HitCooldownFrames;
            proj.HitIdentityPolicy = p.HitIdentityPolicy;
            proj.LastHitCollider = default;
            proj.LastHitAllowedFrame = 0;
            proj.IsSuspended = p.StartSuspended;
            proj.MaxDistanceResponse = p.MaxDistanceResponse;
            proj.ArrivedFrame = -1;
            proj.PatternSlotIndex = p.PatternSlotIndex;
            proj.PatternSlotCount = p.PatternSlotCount;

            _active.Add(proj);
            return proj.Id;
        }

        internal void CopyStageStates(List<ProjectileStageState> destination)
        {
            destination.Clear();
            foreach (var projectile in _active)
                if (projectile != null) destination.Add(new ProjectileStageState(projectile));
        }

        /// <summary>
        /// 尝试读取活动弹体的浮点视图；未找到时返回假且输出默认值。
        /// </summary>
        public bool TryGetRuntimeState(ProjectileId id, out ProjectileRuntimeState state)
        {
            var projectile = Find(id);
            if (projectile == null)
            {
                state = default;
                return false;
            }

            state = new ProjectileRuntimeState(
                projectile.Id,
                projectile.Position.ToVec3(),
                projectile.Direction.ToVec3(),
                projectile.LauncherActorId,
                projectile.RootActorId,
                projectile.PatternSlotIndex,
                projectile.PatternSlotCount,
                projectile.IsSuspended,
                projectile.SpawnPosition.ToVec3(),
                projectile.DistanceTravelled.ToSingle(),
                projectile.SpawnFrame,
                projectile.ElapsedSeconds.ToSingle(), projectile.ArrivedFrame,
                projectile.TrackingTargetActorId == 0 && projectile.BounceSearchRadius == Fixed64.Zero &&
                projectile.MaxDistanceResponse == ProjectileMaxDistanceResponse.Exit && projectile.ReturnAfterFrames == 0 &&
                !projectile.IsReturning && projectile.DistanceLeft > Fixed64.Zero
                    ? (projectile.DistanceTravelled + projectile.DistanceLeft).ToSingle() : 0f);
            return true;
        }

        /// <summary>
        /// 定点运动学视图（内部/测试用）：不经 float 边界损耗，直接暴露 raw 位，
        /// 供确定性测试断言与诊断。
        /// </summary>
        internal bool TryGetFixedKinematics(ProjectileId id, out FixedVec3 position, out FixedVec3 direction)
        {
            var projectile = Find(id);
            position = projectile != null ? projectile.Position : FixedVec3.Zero;
            direction = projectile != null ? projectile.Direction : FixedVec3.Zero;
            return projectile != null;
        }

        /// <summary>
        /// 改写活动弹体的当前位置，不重置出生位置、运动方向或已走距离；未找到时返回假。
        /// </summary>
        public bool TrySetPosition(ProjectileId id, in Vec3 position)
        {
            var projectile = Find(id);
            if (projectile == null) return false;
            projectile.Position = position.ToFixed();
            return true;
        }

        /// <summary>
        /// 解除活动弹体的暂停状态；未找到或已记录出程到达帧时返回假。
        /// </summary>
        public bool ResumeSimulation(ProjectileId id)
        {
            var projectile = Find(id);
            if (projectile == null) return false;
            if (projectile.ArrivedFrame >= 0) return false;
            projectile.IsSuspended = false;
            return true;
        }

        /// <summary>
        /// 导出指定帧的投射物快照，包含活动顺序、定点字段原始值和后续分配游标；帧号仅标记载荷，不触发推进。
        /// </summary>
        public byte[] ExportRollback(FrameIndex frame) => MemoryPackSerializer.Serialize(CaptureState(frame));

        internal ProjectileWorldSnapshotPayload CaptureState(FrameIndex frame, Predicate<IProjectileHitFilter>? validateLocalFilter = null)
        {
            var items = new ProjectileWorldSnapshotItem[_active.Count];
            for (int i = 0; i < _active.Count; i++)
            {
                var p = _active[i];
                if (p == null) continue;
                if (validateLocalFilter != null && (p.HitPolicy is not ExitOnHitPolicy ||
                    p.HitFilterKey != 0 && !validateLocalFilter(p.HitFilter)))
                    throw new InvalidOperationException("Unsupported local flight policy or filter.");
                items[i] = new ProjectileWorldSnapshotItem(
                    id: p.Id.Value,
                    ownerId: p.OwnerId,
                    positionX: p.Position.X.RawValue,
                    positionY: p.Position.Y.RawValue,
                    positionZ: p.Position.Z.RawValue,
                    directionX: p.Direction.X.RawValue,
                    directionY: p.Direction.Y.RawValue,
                    directionZ: p.Direction.Z.RawValue,
                    speedRaw: p.Speed.RawValue,
                    lifetimeFramesLeft: p.LifetimeFramesLeft,
                    distanceLeftRaw: p.DistanceLeft.RawValue,
                    collisionLayerMask: p.CollisionLayerMask,
                    ignoreCollider: p.IgnoreCollider.Value,
                    halfExtentsX: p.CollisionHalfExtents.X.RawValue,
                    halfExtentsY: p.CollisionHalfExtents.Y.RawValue,
                    halfExtentsZ: p.CollisionHalfExtents.Z.RawValue,
                    hitsRemaining: p.HitsRemaining,
                    hitPolicyKind: p.HitPolicyKind,
                    hitPolicyParam: p.HitPolicyParam,
                    tickIntervalFrames: p.TickIntervalFrames,
                    nextTickFrame: p.NextTickFrame,
                    templateId: p.TemplateId,
                    launcherActorId: p.LauncherActorId,
                    rootActorId: p.RootActorId,
                    spawnFrame: p.SpawnFrame,
                    spawnPositionX: p.SpawnPosition.X.RawValue,
                    spawnPositionY: p.SpawnPosition.Y.RawValue,
                    spawnPositionZ: p.SpawnPosition.Z.RawValue,
                    distanceTravelledRaw: p.DistanceTravelled.RawValue,
                    elapsedSecondsRaw: p.ElapsedSeconds.RawValue,
                    returnAfterFrames: p.ReturnAfterFrames,
                    returnSpeedRaw: p.ReturnSpeed.RawValue,
                    returnStopDistanceRaw: p.ReturnStopDistance.RawValue,
                    isReturning: p.IsReturning ? 1 : 0,
                    isSuspended: p.IsSuspended ? 1 : 0,
                    patternSlotIndex: p.PatternSlotIndex,
                    patternSlotCount: p.PatternSlotCount,
                    trackingTargetActorId: p.TrackingTargetActorId,
                    trackingArcHeightRaw: p.TrackingArcHeight.RawValue,
                    trackingArcDurationRaw: p.TrackingArcDuration.RawValue,
                    trackingArcElapsedRaw: p.TrackingArcElapsed.RawValue,
                    trackingArcStartYRaw: p.TrackingArcStartY.RawValue,
                    trackingArcEndYRaw: p.TrackingArcEndY.RawValue,
                    hitActorIds: p.HitActorIds.ToArray(),
                    trackingArcDurationConfigured: p.TrackingArcDurationConfigured ? 1 : 0,
                    bounceSearchRadiusRaw: p.BounceSearchRadius.RawValue,
                    trackingArcHeightPerUnitRaw: p.TrackingArcHeightPerUnit.RawValue,
                    trackingArcBaseHeightRaw: p.TrackingArcBaseHeight.RawValue,
                    totalHitCount: p.TotalHitCount,
                    hitFilterKey: p.HitFilterKey,
                    hitCooldownFrames: p.HitCooldownFrames,
                    lastHitCollider: p.LastHitCollider.Value,
                    lastHitAllowedFrame: p.LastHitAllowedFrame,
                    hitIdentityPolicy: p.HitIdentityPolicy,
                    maxDistanceResponse: p.MaxDistanceResponse, arrivedFrame: p.ArrivedFrame, returnHitActorIds: p.ReturnHitActorIds.ToArray(),
                    hitFilterSnapshot: validateLocalFilter == null
                        ? (p.HitFilter as IProjectileHitFilterSnapshotSource)?.CaptureSnapshot() : null
                );
            }

            return new ProjectileWorldSnapshotPayload(
                version: 18,
                frame: frame,
                nextId: _nextId,
                items: items,
                nextHitFilterKey: _nextHitFilterKey
            );
        }

        /// <summary>
        /// 读取并校验非空回滚载荷；按需核对调用方指定的帧，不修改世界。
        /// </summary>
        internal static ProjectileWorldSnapshotPayload ReadRollbackSnapshot(byte[] payload, FrameIndex? frame = null)
        {
            if (payload == null || payload.Length == 0)
                throw new InvalidOperationException("Missing projectile world rollback payload.");
            var snap = MemoryPackSerializer.Deserialize<ProjectileWorldSnapshotPayload>(payload);
            ValidateState(in snap, frame);
            return snap;
        }

        /// <summary>
        /// 校验版本、帧号、分配范围及条目之间的身份和状态约束，不构造策略或解析过滤器。
        /// </summary>
        internal static void ValidateState(in ProjectileWorldSnapshotPayload snap, FrameIndex? frame)
        {
            if (snap.Version != 18) throw new InvalidOperationException("Unsupported projectile rollback version.");
            if ((frame.HasValue && snap.Frame.Value != frame.Value.Value) || snap.NextId <= 0 ||
                snap.NextHitFilterKey <= 0 || snap.Items == null)
                throw new InvalidOperationException("Invalid projectile rollback frame or allocator.");
            var ids = new HashSet<int>();
            foreach (var item in snap.Items ?? Array.Empty<ProjectileWorldSnapshotItem>())
            {
                if (item.Id <= 0 || item.Id >= snap.NextId || !ids.Add(item.Id) ||
                    item.HitFilterKey < 0 || item.HitFilterKey >= snap.NextHitFilterKey ||
                    item.HitFilterSnapshot != null && item.HitFilterSnapshot.Length > 0 && item.HitFilterKey == 0)
                    throw new InvalidOperationException("Invalid projectile rollback identity or filter allocator.");
                if (item.HitIdentityPolicy != ProjectileHitIdentityPolicy.Collider &&
                    item.HitIdentityPolicy != ProjectileHitIdentityPolicy.OncePerActor &&
                    item.HitIdentityPolicy != ProjectileHitIdentityPolicy.OncePerActorPerLeg)
                    throw new InvalidOperationException("Invalid projectile hit identity snapshot.");
                ProjectileHitPolicyFactory.ValidateRegisteredKind(item.HitPolicyKind);
                if ((item.MaxDistanceResponse != ProjectileMaxDistanceResponse.Exit &&
                     item.MaxDistanceResponse != ProjectileMaxDistanceResponse.SuspendAtDestination &&
                     item.MaxDistanceResponse != ProjectileMaxDistanceResponse.ReturnToSource) ||
                    item.ArrivedFrame < -1 || (item.ArrivedFrame >= 0 &&
                    !((item.MaxDistanceResponse == ProjectileMaxDistanceResponse.SuspendAtDestination && item.IsSuspended != 0) ||
                      (item.MaxDistanceResponse == ProjectileMaxDistanceResponse.ReturnToSource && item.IsReturning != 0))))
                    throw new InvalidOperationException("Invalid projectile destination snapshot.");
            }
        }

        /// <summary>
        /// 检查快照是否具备角色身份与过滤器恢复依赖；存在解析器不意味着具体载荷一定可恢复。
        /// </summary>
        internal void ValidateRollbackDependencies(in ProjectileWorldSnapshotPayload snapshot)
        {
            foreach (var item in snapshot.Items ?? Array.Empty<ProjectileWorldSnapshotItem>())
            {
                ValidateHitIdentity(item.HitIdentityPolicy);
                if (item.HitFilterSnapshot != null && item.HitFilterSnapshot.Length > 0)
                {
                    if (!(_hitFilterResolver is IProjectileHitFilterSnapshotResolver))
                        throw new InvalidOperationException("Projectile filter snapshot requires a snapshot resolver.");
                }
                else if (item.HitFilterKey > 0 && !_hitFilters.ContainsKey(item.HitFilterKey) && _hitFilterResolver == null)
                    throw new InvalidOperationException("Projectile filter key has no registered instance or resolver.");
            }
        }

        /// <summary>
        /// 还原投射物帧状态；先校验全部条目并准备策略与过滤器，再替换当前对象。
        /// 空载荷保留清空语义，外部构造器或解析器失败不会先清空当前投射物。
        /// </summary>
        public void ImportRollback(FrameIndex frame, byte[] payload)
        {
            if (payload == null || payload.Length == 0) { Clear(); return; }
            var snap = ReadRollbackSnapshot(payload, frame);
            ImportState(in snap);
        }

        internal void ImportState(in ProjectileWorldSnapshotPayload snap, IProjectileHitFilter? localFilter = null,
            bool exactLocalLifetime = false)
        {
            if (localFilter == null) ValidateRollbackDependencies(in snap);
            CommitRollbackState(PrepareRollbackState(in snap, localFilter), exactLocalLifetime);
        }

        /// <summary>
        /// 保存提交前准备好的快照、逐项策略和过滤器，以及按键归集的过滤器实例。
        /// </summary>
        internal readonly struct PreparedRollbackState
        {
            internal readonly ProjectileWorldSnapshotPayload Snapshot;
            internal readonly IProjectileHitPolicy[] Policies;
            internal readonly IProjectileHitFilter[] Filters;
            internal readonly Dictionary<int, IProjectileHitFilter> PhysicalFilters;

            internal PreparedRollbackState(in ProjectileWorldSnapshotPayload snapshot, IProjectileHitPolicy[] policies,
                IProjectileHitFilter[] filters, Dictionary<int, IProjectileHitFilter> physicalFilters)
            {
                Snapshot = snapshot;
                Policies = policies;
                Filters = filters;
                PhysicalFilters = physicalFilters;
            }
        }

        internal PreparedRollbackState PrepareRollbackState(in ProjectileWorldSnapshotPayload snap,
            IProjectileHitFilter? localFilter = null)
        {
            var items = snap.Items ?? Array.Empty<ProjectileWorldSnapshotItem>();
            var policies = new IProjectileHitPolicy[items.Length];
            var filters = new IProjectileHitFilter[items.Length];
            var preparedFilters = new Dictionary<int, IProjectileHitFilter>();
            /*
             * 外部扩展的构造和解析可能失败，因此准备阶段不写入活动对象或过滤器索引。
             * 预检仅检查数据和依赖是否具备，不调用扩展工厂或过滤器解析器。
             */
            for (var i = 0; i < items.Length; i++)
            {
                policies[i] = ProjectileHitPolicyFactory.Create(items[i].HitPolicyKind, items[i].HitPolicyParam);
                var item = items[i];
                if (item.HitFilterKey > 0 && localFilter != null)
                    filters[i] = localFilter;
                else if ((item.HitFilterSnapshot == null || item.HitFilterSnapshot.Length == 0) &&
                    preparedFilters.TryGetValue(item.HitFilterKey, out var prepared))
                    filters[i] = prepared;
                else
                    filters[i] = PrepareRollbackHitFilter(item.HitFilterKey, item.HitFilterSnapshot);
                preparedFilters[item.HitFilterKey] = filters[i];
            }
            return new PreparedRollbackState(in snap, policies, filters, preparedFilters);
        }

        /// <summary>
        /// 提交已准备状态并回收旧活动对象；本地精确恢复保留非正的寿命预算，普通恢复将其视为最大预算。
        /// </summary>
        internal void CommitRollbackState(in PreparedRollbackState prepared, bool exactLocalLifetime = false)
        {
            var snap = prepared.Snapshot;
            var filters = prepared.Filters;
            var policies = prepared.Policies;
            Clear();
            _nextId = snap.NextId;
            _nextHitFilterKey = snap.NextHitFilterKey;
            TrimHitFilters(_nextHitFilterKey);

            if (snap.Items == null || snap.Items.Length == 0) return;

            for (int i = 0; i < snap.Items.Length; i++)
            {
                var it = snap.Items[i];
                if (it.HitFilterKey > 0)
                {
                    if (_hitFilters.TryGetValue(it.HitFilterKey, out var previous)) _hitFilterKeys.Remove(previous);
                    _hitFilters[it.HitFilterKey] = filters[i];
                    _hitFilterKeys[filters[i]] = it.HitFilterKey;
                }

                var p = Pool.Get();
                p.Id = new ProjectileId(it.Id);
                p.OwnerId = it.OwnerId;
                p.TemplateId = it.TemplateId;
                p.LauncherActorId = it.LauncherActorId;
                p.RootActorId = it.RootActorId;
                p.SpawnFrame = it.SpawnFrame;
                p.SpawnPosition = new FixedVec3(
                    Fixed64.FromRaw(it.SpawnPositionX),
                    Fixed64.FromRaw(it.SpawnPositionY),
                    Fixed64.FromRaw(it.SpawnPositionZ));
                p.DistanceTravelled = Fixed64.FromRaw(it.DistanceTravelledRaw);
                p.ElapsedSeconds = Fixed64.FromRaw(it.ElapsedSecondsRaw);
                p.Position = new FixedVec3(
                    Fixed64.FromRaw(it.PositionX),
                    Fixed64.FromRaw(it.PositionY),
                    Fixed64.FromRaw(it.PositionZ));
                p.Direction = new FixedVec3(
                    Fixed64.FromRaw(it.DirectionX),
                    Fixed64.FromRaw(it.DirectionY),
                    Fixed64.FromRaw(it.DirectionZ));
                p.Speed = Fixed64.FromRaw(it.SpeedRaw);
                p.TrackingTargetActorId = it.TrackingTargetActorId;
                p.TrackingArcHeight = Fixed64.FromRaw(it.TrackingArcHeightRaw);
                p.TrackingArcBaseHeight = Fixed64.FromRaw(it.TrackingArcBaseHeightRaw);
                p.TrackingArcHeightPerUnit = Fixed64.FromRaw(it.TrackingArcHeightPerUnitRaw);
                p.TrackingArcDuration = Fixed64.FromRaw(it.TrackingArcDurationRaw);
                p.TrackingArcDurationConfigured = it.TrackingArcDurationConfigured != 0;
                p.TrackingArcElapsed = Fixed64.FromRaw(it.TrackingArcElapsedRaw);
                p.TrackingArcStartY = Fixed64.FromRaw(it.TrackingArcStartYRaw);
                p.TrackingArcEndY = Fixed64.FromRaw(it.TrackingArcEndYRaw);
                p.BounceSearchRadius = Fixed64.FromRaw(it.BounceSearchRadiusRaw);
                if (it.HitActorIds != null) p.HitActorIds.AddRange(it.HitActorIds);
                if (it.ReturnHitActorIds != null) p.ReturnHitActorIds.AddRange(it.ReturnHitActorIds);
                p.ReturnAfterFrames = it.ReturnAfterFrames;
                p.ReturnSpeed = Fixed64.FromRaw(it.ReturnSpeedRaw);
                p.ReturnStopDistance = Fixed64.FromRaw(it.ReturnStopDistanceRaw);
                p.IsReturning = it.IsReturning != 0;
                p.LifetimeFramesLeft = exactLocalLifetime || it.LifetimeFramesLeft > 0 ? it.LifetimeFramesLeft : int.MaxValue;
                p.DistanceLeft = Fixed64.FromRaw(it.DistanceLeftRaw);
                p.CollisionLayerMask = it.CollisionLayerMask;
                p.IgnoreCollider = new ColliderId(it.IgnoreCollider);
                p.CollisionHalfExtents = new FixedVec3(
                    Fixed64.FromRaw(it.HalfExtentsX),
                    Fixed64.FromRaw(it.HalfExtentsY),
                    Fixed64.FromRaw(it.HalfExtentsZ));
                p.HitsRemaining = it.HitsRemaining;
                p.HitPolicyKind = it.HitPolicyKind;
                p.HitIdentityPolicy = it.HitIdentityPolicy;
                p.HitPolicyParam = it.HitPolicyParam;
                p.HitPolicy = policies[i];
                p.TickIntervalFrames = it.TickIntervalFrames;
                p.NextTickFrame = it.NextTickFrame;
                p.TotalHitCount = it.TotalHitCount;
                p.HitFilterKey = it.HitFilterKey;
                p.HitFilter = filters[i];
                p.HitCooldownFrames = it.HitCooldownFrames;
                p.LastHitCollider = new ColliderId(it.LastHitCollider);
                p.LastHitAllowedFrame = it.LastHitAllowedFrame;
                p.IsSuspended = it.IsSuspended != 0;
                p.MaxDistanceResponse = it.MaxDistanceResponse;
                p.ArrivedFrame = it.ArrivedFrame;
                p.PatternSlotIndex = it.PatternSlotIndex;
                p.PatternSlotCount = it.PatternSlotCount;

                _active.Add(p);
            }
        }

        private int BindHitFilter(IProjectileHitFilter filter, int requestedKey)
        {
            if (filter == null || ReferenceEquals(filter, DefaultProjectileHitFilter.Instance)) return 0;

            if (requestedKey > 0)
            {
                if (_hitFilters.TryGetValue(requestedKey, out var existing) &&
                    !ReferenceEquals(existing, filter))
                    throw new InvalidOperationException($"Projectile hit filter key {requestedKey} is already bound to another instance.");

                _hitFilters[requestedKey] = filter;
                _hitFilterKeys[filter] = requestedKey;
                if (_nextHitFilterKey <= requestedKey) _nextHitFilterKey = requestedKey + 1;
                return requestedKey;
            }

            if (_hitFilterKeys.TryGetValue(filter, out var existingKey)) return existingKey;
            while (_nextHitFilterKey <= 0 || _hitFilters.ContainsKey(_nextHitFilterKey))
                _nextHitFilterKey++;
            var key = _nextHitFilterKey++;
            _hitFilters[key] = filter;
            _hitFilterKeys[filter] = key;
            return key;
        }

        private IProjectileHitFilter ResolveHitFilter(int key)
        {
            if (key <= 0) return DefaultProjectileHitFilter.Instance;
            if (_hitFilters.TryGetValue(key, out var filter) && filter != null) return filter;

            filter = _hitFilterResolver?.Resolve(key);
            if (filter == null)
                throw new InvalidOperationException($"Projectile hit filter key {key} is not registered and no resolver returned an instance.");
            BindHitFilter(filter, key);
            return filter;
        }

        internal void ValidateScheduleHitIdentity(ProjectileHitIdentityPolicy policy) => ValidateHitIdentity(policy);

        internal int FindRollbackHitFilterKey(IProjectileHitFilter filter)
        {
            return filter != null && _hitFilterKeys.TryGetValue(filter, out var key) ? key : 0;
        }

        internal IProjectileHitFilter FindRollbackHitFilter(int key) =>
            _hitFilters.TryGetValue(key, out var filter) ? filter : null;

        internal void ValidateScheduleHitFilter(int key, byte[] snapshot)
        {
            if (key < 0) throw new InvalidOperationException("Invalid schedule filter key.");
            if (snapshot != null && snapshot.Length > 0)
            {
                if (!(_hitFilterResolver is IProjectileHitFilterSnapshotResolver))
                    throw new InvalidOperationException("Schedule filter requires a snapshot resolver.");
            }
            else if (key <= 0 || !_hitFilters.ContainsKey(key) && _hitFilterResolver == null)
                throw new InvalidOperationException("Schedule filter has no stable data or dependency.");
        }

        internal IProjectileHitFilter PrepareScheduleHitFilter(int key, byte[] snapshot,
            in PreparedRollbackState physical, out bool replaceBinding)
        {
            /*
             * 按将要提交的索引解析：优先复用恢复后的弹体过滤器，
             * 其次只考虑不会被分配器水位裁掉的旧绑定。
             */
            replaceBinding = false;
            if (key > 0 && physical.PhysicalFilters.TryGetValue(key, out var shared)) return shared;

            var nextKey = physical.Snapshot.NextHitFilterKey;
            replaceBinding = key > 0 && key < nextKey && _hitFilters.ContainsKey(key);
            return snapshot != null && snapshot.Length > 0
                ? RestoreHitFilterSnapshot(snapshot) : PrepareRollbackHitFilter(key, snapshot, nextKey);
        }

        internal void CommitScheduleHitFilterBinding(int key, IProjectileHitFilter filter)
        {
            _hitFilterKeys.Remove(_hitFilters[key]);
            _hitFilters[key] = filter;
            _hitFilterKeys[filter] = key;
        }

        private IProjectileHitFilter PrepareRollbackHitFilter(int key, byte[]? snapshot, int? retainedKeyLimit = null)
        {
            if (snapshot == null || snapshot.Length == 0)
            {
                if (key <= 0) return DefaultProjectileHitFilter.Instance;
                if ((!retainedKeyLimit.HasValue || key < retainedKeyLimit.Value) &&
                    _hitFilters.TryGetValue(key, out var existing) && existing != null) return existing;
                var resolved = _hitFilterResolver?.Resolve(key);
                if (resolved == null)
                    throw new InvalidOperationException($"Projectile hit filter key {key} could not be resolved.");
                return resolved;
            }
            if (key <= 0 || !(_hitFilterResolver is IProjectileHitFilterSnapshotResolver))
                throw new InvalidOperationException("Projectile filter snapshot requires a snapshot resolver and a positive filter key.");
            return RestoreHitFilterSnapshot(snapshot);
        }

        private IProjectileHitFilter RestoreHitFilterSnapshot(byte[] snapshot)
        {
            if (!(_hitFilterResolver is IProjectileHitFilterSnapshotResolver resolver))
                throw new InvalidOperationException("Projectile filter snapshot requires a snapshot resolver.");
            var filter = resolver.ResolveSnapshot(snapshot);
            if (filter == null) throw new InvalidOperationException("Projectile filter snapshot resolver returned no filter.");
            return filter;
        }

        private void TrimHitFilters(int nextKey)
        {
            if (_hitFilters.Count == 0) return;
            var removed = new List<IProjectileHitFilter>();
            var keys = new List<int>();
            foreach (var pair in _hitFilters)
            {
                if (pair.Key >= nextKey)
                {
                    keys.Add(pair.Key);
                    removed.Add(pair.Value);
                }
            }
            for (var i = 0; i < keys.Count; i++) _hitFilters.Remove(keys[i]);
            for (var i = 0; i < removed.Count; i++) _hitFilterKeys.Remove(removed[i]);
        }

        /// <summary>
        /// 清空活动弹体并归还对象池，不生成退出事件，也不重置分配游标、已注册过滤器或外部提供者。
        /// </summary>
        public void Clear()
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var p = _active[i];
                if (p != null) Pool.Release(p);
            }
            _active.Clear();
        }

        /// <summary>
        /// 主动移除弹体并丢弃退出通知；未找到时返回假。
        /// </summary>
        public bool Despawn(ProjectileId id)
        {
            return Despawn(id, frame: 0, ProjectileExitReason.Manual, out _);
        }

        /// <summary>
        /// 以调用方给定的帧和原因移除弹体，输出移除前的退出记录；未找到时返回假并输出默认值。
        /// </summary>
        public bool Despawn(
            ProjectileId id,
            int frame,
            ProjectileExitReason reason,
            out ProjectileExitEvent exitEvent)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                var p = _active[i];
                if (p == null) continue;
                if (p.Id.Value != id.Value) continue;

                exitEvent = new ProjectileExitEvent(
                    p.Id,
                    p.OwnerId,
                    p.TemplateId,
                    p.LauncherActorId,
                    p.RootActorId,
                    reason,
                    frame,
                    p.Position.ToVec3());
                RemoveAtSwapBack(i);
                return true;
            }

            exitEvent = default;
            return false;
        }

        /// <summary>
        /// 兼容浮点步长的推进入口；将秒数转为定点后委托给定点重载。
        /// </summary>
        public void Tick(int frame, float fixedDeltaSeconds, List<ProjectileHitEvent> hitEvents, List<ProjectileExitEvent> exitEvents, List<ProjectileTickEvent> tickEvents, List<ProjectileArrivalEvent> arrivalEvents = null)
        {
            /*
             * 兼容入口仅在边界转换一次步长；能直接提供定点步长的调用方应使用定点重载。
             */
            Tick(frame, Fixed64.FromSingle(fixedDeltaSeconds), hitEvents, exitEvents, tickEvents, arrivalEvents);
        }

        /// <summary>
        /// 使用调用方提供的帧和定点步长推进活动弹体，按事件类别追加到非空列表，不清空已有记录，也不保证按标识排序。
        /// </summary>
        public void Tick(int frame, Fixed64 fixedDeltaSeconds, List<ProjectileHitEvent> hitEvents, List<ProjectileExitEvent> exitEvents, List<ProjectileTickEvent> tickEvents, List<ProjectileArrivalEvent> arrivalEvents = null)
        {
            if (_active.Count == 0) return;

            for (int i = 0; i < _active.Count; i++)
            {
                if (TickProjectile(i, frame, fixedDeltaSeconds, hitEvents, exitEvents, tickEvents, arrivalEvents))
                {
                    RemoveAtSwapBack(i);
                    i--;
                }
            }
        }

        /// <summary>
        /// 按当前帧检查周期通知；即使不收集事件，到期时也会更新下一次触发帧。
        /// </summary>
        private static void EmitTickIfDue(Projectile p, int frame, List<ProjectileTickEvent> tickEvents)
        {
            if (p.TickIntervalFrames <= 0) return;
            if (p.NextTickFrame <= 0) p.NextTickFrame = frame;
            if (frame < p.NextTickFrame) return;

            tickEvents?.Add(new ProjectileTickEvent(p.Id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, frame, p.Position.ToVec3()));
            p.NextTickFrame = frame + p.TickIntervalFrames;
        }

        private bool TryResolveReturnTarget(int launcherActorId, int rootActorId, out Vec3 position)
        {
            position = Vec3.Zero;
            if (_returnTargetProvider == null) return false;

            if (launcherActorId > 0 && _returnTargetProvider.TryGetReturnTargetPosition(launcherActorId, out position))
            {
                return true;
            }

            return rootActorId > 0 && rootActorId != launcherActorId && _returnTargetProvider.TryGetReturnTargetPosition(rootActorId, out position);
        }

        private Projectile Find(ProjectileId id)
        {
            if (id.Value <= 0) return null;
            for (var i = 0; i < _active.Count; i++)
            {
                var projectile = _active[i];
                if (projectile != null && projectile.Id.Equals(id)) return projectile;
            }

            return null;
        }

        /// <summary>
        /// 用末尾弹体填补删除位置并回收旧弹体，不维持插入顺序。
        /// </summary>
        private void RemoveAtSwapBack(int index)
        {
            var last = _active.Count - 1;
            var p = _active[index];

            if (index != last)
            {
                _active[index] = _active[last];
            }
            _active.RemoveAt(last);

            if (p != null)
            {
                Pool.Release(p);
            }
        }

        private static ProjectileCollisionResponse ResolveCollisionResponse(Projectile projectile, ColliderId collider, int frame)
        {
            if (projectile.HitFilter is IProjectileCollisionResponseResolver resolver)
            {
                return resolver.ResolveCollision(projectile.OwnerId, collider, frame);
            }

            return projectile.HitFilter == null || projectile.HitFilter.ShouldHit(projectile.OwnerId, collider, frame)
                ? ProjectileCollisionResponse.Hit
                : ProjectileCollisionResponse.Ignore;
        }


    }



    /// <summary>
    /// 投射物世界回滚载荷，保存一个帧边界上的活动条目及后续标识分配状态。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct ProjectileWorldSnapshotPayload
    {
        /// <summary>
        /// 载荷结构版本；世界导入要求版本与当前实现一致。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Version;
        /// <summary>
        /// 标记载荷对应的模拟帧，导入时用于核对帧号。
        /// </summary>
        [MemoryPackOrder(1)] public readonly FrameIndex Frame;
        /// <summary>
        /// 恢复后用于分配下一个投射物标识的游标，应大于现有条目标识。
        /// </summary>
        [MemoryPackOrder(2)] public readonly int NextId;
        /// <summary>
        /// 按活动列表顺序保存的投射物条目，恢复时沿用该顺序。
        /// </summary>
        [MemoryPackOrder(3)] public readonly ProjectileWorldSnapshotItem[] Items;
        /// <summary>
        /// 过滤器键的分配游标；回滚会清除不早于该游标的现有绑定。
        /// </summary>
        [MemoryPackOrder(4)] public readonly int NextHitFilterKey;

        /// <summary>
        /// 构造世界快照载荷；条目数组直接保存，校验由导入流程执行。
        /// </summary>
        public ProjectileWorldSnapshotPayload(int version, FrameIndex frame, int nextId, ProjectileWorldSnapshotItem[] items, int nextHitFilterKey = 1)
        {
            Version = version;
            Frame = frame;
            NextId = nextId;
            Items = items;
            NextHitFilterKey = nextHitFilterKey;
        }
    }


    /// <summary>
    /// 回滚快照中的单个投射物条目；定点运动值按 Q32.32 原始整数存储，避免恢复时经过浮点往返。
    /// 策略按种类和参数重建，过滤器通过注册键或专用快照恢复。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct ProjectileWorldSnapshotItem
    {
        /// <summary>
        /// 世界分配的投射物标识，导入时同一批次内不可重复。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Id;
        /// <summary>
        /// 所属方标识，用于恢复后继续执行过滤和选目标。
        /// </summary>
        [MemoryPackOrder(1)] public readonly int OwnerId;
        /// <summary>
        /// 当前位置横轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(2)] public readonly long PositionX;
        /// <summary>
        /// 当前位置竖轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(3)] public readonly long PositionY;
        /// <summary>
        /// 当前位置纵轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(4)] public readonly long PositionZ;
        /// <summary>
        /// 当前运动方向横轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(5)] public readonly long DirectionX;
        /// <summary>
        /// 当前运动方向竖轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(6)] public readonly long DirectionY;
        /// <summary>
        /// 当前运动方向纵轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(7)] public readonly long DirectionZ;
        /// <summary>
        /// 基础速度的定点原始值；返程可使用独立速度。
        /// </summary>
        [MemoryPackOrder(8)] public readonly long SpeedRaw;
        /// <summary>
        /// 捕获时的剩余存活帧数；普通导入和本地精确恢复对非正值的处理不同。
        /// </summary>
        [MemoryPackOrder(9)] public readonly int LifetimeFramesLeft;
        /// <summary>
        /// 剩余出程距离预算的定点原始值；非正值不启用扫掠距离限制。
        /// </summary>
        [MemoryPackOrder(10)] public readonly long DistanceLeftRaw;
        /// <summary>
        /// 恢复后传给碰撞查询的层掩码。
        /// </summary>
        [MemoryPackOrder(11)] public readonly int CollisionLayerMask;
        /// <summary>
        /// 预先忽略的碰撞体原始标识；零表示未指定。
        /// </summary>
        [MemoryPackOrder(12)] public readonly int IgnoreCollider;
        /// <summary>
        /// 剩余命中次数预算，由恢复后的策略继续消耗。
        /// </summary>
        [MemoryPackOrder(13)] public readonly int HitsRemaining;
        /// <summary>
        /// 用于重建命中策略的种类标识。
        /// </summary>
        [MemoryPackOrder(14)] public readonly ProjectileHitPolicyKind HitPolicyKind;
        /// <summary>
        /// 用于重建命中策略的配置参数，不是当前剩余预算。
        /// </summary>
        [MemoryPackOrder(15)] public readonly int HitPolicyParam;
        /// <summary>
        /// 周期通知的帧间隔；非正值关闭。
        /// </summary>
        [MemoryPackOrder(16)] public readonly int TickIntervalFrames;
        /// <summary>
        /// 下一次允许记录周期通知的帧；非正值在首次检查时初始化。
        /// </summary>
        [MemoryPackOrder(17)] public readonly int NextTickFrame;

        /// <summary>
        /// 投射物模板标识，用于恢复后输出关联事件。
        /// </summary>
        [MemoryPackOrder(18)] public readonly int TemplateId;
        /// <summary>
        /// 直接发射角色的标识，返程优先查询该角色。
        /// </summary>
        [MemoryPackOrder(19)] public readonly int LauncherActorId;
        /// <summary>
        /// 发射链根角色的标识，可作为直接发射者不可用时的返程目标。
        /// </summary>
        [MemoryPackOrder(20)] public readonly int RootActorId;
        /// <summary>
        /// 原始出生帧，用于相对帧计算与事件记录。
        /// </summary>
        [MemoryPackOrder(21)] public readonly int SpawnFrame;
        /// <summary>
        /// 定时返程的帧差阈值；非正值不启用。
        /// </summary>
        [MemoryPackOrder(22)] public readonly int ReturnAfterFrames;
        /// <summary>
        /// 返程速度的定点原始值，非正值时沿用基础速度。
        /// </summary>
        [MemoryPackOrder(23)] public readonly long ReturnSpeedRaw;
        /// <summary>
        /// 返程停靠距离的定点原始值，负值关闭到达距离检查。
        /// </summary>
        [MemoryPackOrder(24)] public readonly long ReturnStopDistanceRaw;
        /// <summary>
        /// 返程状态标记；零表示否，非零表示是。
        /// </summary>
        [MemoryPackOrder(25)] public readonly int IsReturning;
        /// <summary>
        /// 暂停状态标记；暂停时不推进运动和寿命，但仍可记录周期通知。
        /// </summary>
        [MemoryPackOrder(26)] public readonly int IsSuspended;
        /// <summary>
        /// 发射阵型中的槽位索引。
        /// </summary>
        [MemoryPackOrder(27)] public readonly int PatternSlotIndex;
        /// <summary>
        /// 此次发射阵型的槽位总数。
        /// </summary>
        [MemoryPackOrder(28)] public readonly int PatternSlotCount;
        /// <summary>
        /// 正值表示当前追踪角色；处于返程时改用返程目标查询。
        /// </summary>
        [MemoryPackOrder(29)] public readonly int TrackingTargetActorId;
        /// <summary>
        /// 碰撞盒横轴半尺寸的定点原始值。
        /// </summary>
        [MemoryPackOrder(30)] public readonly long HalfExtentsX;
        /// <summary>
        /// 碰撞盒竖轴半尺寸的定点原始值。
        /// </summary>
        [MemoryPackOrder(31)] public readonly long HalfExtentsY;
        /// <summary>
        /// 碰撞盒纵轴半尺寸的定点原始值。
        /// </summary>
        [MemoryPackOrder(32)] public readonly long HalfExtentsZ;
        /// <summary>
        /// 当前追踪段计算后的完整弧高定点原始值。
        /// </summary>
        [MemoryPackOrder(33)] public readonly long TrackingArcHeightRaw;
        /// <summary>
        /// 当前追踪段时长的定点原始值。
        /// </summary>
        [MemoryPackOrder(34)] public readonly long TrackingArcDurationRaw;
        /// <summary>
        /// 当前追踪段已经推进的秒数，按定点原始值保存。
        /// </summary>
        [MemoryPackOrder(35)] public readonly long TrackingArcElapsedRaw;
        /// <summary>
        /// 当前追踪段起始高度的定点原始值。
        /// </summary>
        [MemoryPackOrder(36)] public readonly long TrackingArcStartYRaw;
        /// <summary>
        /// 当前追踪目标高度的定点原始值。
        /// </summary>
        [MemoryPackOrder(37)] public readonly long TrackingArcEndYRaw;
        /// <summary>
        /// 弹射或按角色去重使用的已命中记录；按程去重时只保存出程记录。
        /// </summary>
        [MemoryPackOrder(38)] public readonly int[] HitActorIds;
        /// <summary>
        /// 弧时长是否由配置明确指定；非零时弹射换目标沿用该时长。
        /// </summary>
        [MemoryPackOrder(39)] public readonly int TrackingArcDurationConfigured;
        /// <summary>
        /// 弹射选目标搜索半径的定点原始值。
        /// </summary>
        [MemoryPackOrder(40)] public readonly long BounceSearchRadiusRaw;
        /// <summary>
        /// 由水平距离缩放弧高的系数，以定点原始值保存。
        /// </summary>
        [MemoryPackOrder(41)] public readonly long TrackingArcHeightPerUnitRaw;
        /// <summary>
        /// 不含距离增量的基础弧高，以定点原始值保存。
        /// </summary>
        [MemoryPackOrder(42)] public readonly long TrackingArcBaseHeightRaw;
        /// <summary>
        /// 已通过命中处理并计入的累计命中次数。
        /// </summary>
        [MemoryPackOrder(43)] public readonly int TotalHitCount;
        /// <summary>
        /// 过滤器注册键；零表示默认过滤器，正值用于绑定恢复后的实例。
        /// </summary>
        [MemoryPackOrder(44)] public readonly int HitFilterKey;
        /// <summary>
        /// 对最近命中碰撞体启用重复命中冷却的帧数。
        /// </summary>
        [MemoryPackOrder(45)] public readonly int HitCooldownFrames;
        /// <summary>
        /// 冷却记录中的最近命中碰撞体原始标识。
        /// </summary>
        [MemoryPackOrder(46)] public readonly int LastHitCollider;
        /// <summary>
        /// 最近命中碰撞体再次允许命中的起始帧。
        /// </summary>
        [MemoryPackOrder(47)] public readonly int LastHitAllowedFrame;
        /// <summary>
        /// 出生位置横轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(48)] public readonly long SpawnPositionX;
        /// <summary>
        /// 出生位置竖轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(49)] public readonly long SpawnPositionY;
        /// <summary>
        /// 出生位置纵轴分量的定点原始值。
        /// </summary>
        [MemoryPackOrder(50)] public readonly long SpawnPositionZ;
        /// <summary>
        /// 已累计飞行路程的定点原始值，与剩余出程预算分别保存。
        /// </summary>
        [MemoryPackOrder(51)] public readonly long DistanceTravelledRaw;
        /// <summary>
        /// 已计入运动状态的模拟秒数，用定点原始值保存。
        /// </summary>
        [MemoryPackOrder(52)] public readonly long ElapsedSecondsRaw;
        /// <summary>
        /// 角色级命中去重方式，决定使用哪一程的命中记录。
        /// </summary>
        [MemoryPackOrder(53)] public readonly ProjectileHitIdentityPolicy HitIdentityPolicy;
        /// <summary>
        /// 过滤器可选的专用恢复数据，非空时需要正键和支持快照的解析器。
        /// </summary>
        [MemoryPackOrder(54)] public readonly byte[] HitFilterSnapshot;
        /// <summary>
        /// 出程预算耗尽后退出、暂停或切入返程的响应方式。
        /// </summary>
        [MemoryPackOrder(55)] public readonly ProjectileMaxDistanceResponse MaxDistanceResponse;
        /// <summary>
        /// 到点暂停或切入距离返程的帧；未记录时为负一。
        /// </summary>
        [MemoryPackOrder(56)] public readonly int ArrivedFrame;
        /// <summary>
        /// 按程去重模式下单独保存的返程命中角色记录。
        /// </summary>
        [MemoryPackOrder(57)] public readonly int[] ReturnHitActorIds;

        /// <summary>
        /// 按传入值构造快照条目，保留定点原始值和数组引用；不在此处校验或恢复运行态。
        /// </summary>
        public ProjectileWorldSnapshotItem(
            int id,
            int ownerId,
            long positionX,
            long positionY,
            long positionZ,
            long directionX,
            long directionY,
            long directionZ,
            long speedRaw,
            int lifetimeFramesLeft,
            long distanceLeftRaw,
            int collisionLayerMask,
            int ignoreCollider,
            long halfExtentsX,
            long halfExtentsY,
            long halfExtentsZ,
            int hitsRemaining,
            ProjectileHitPolicyKind hitPolicyKind,
            int hitPolicyParam,
            int tickIntervalFrames,
            int nextTickFrame,
            int templateId,
            int launcherActorId,
            int rootActorId,
            int spawnFrame,
            int returnAfterFrames,
            long returnSpeedRaw,
            long returnStopDistanceRaw,
            int isReturning,
            int isSuspended,
            int patternSlotIndex,
            int patternSlotCount,
            int trackingTargetActorId,
            long trackingArcHeightRaw = 0,
            long trackingArcDurationRaw = 0,
            long trackingArcElapsedRaw = 0,
            long trackingArcStartYRaw = 0,
            long trackingArcEndYRaw = 0,
            int[] hitActorIds = null,
            int trackingArcDurationConfigured = 0,
            long bounceSearchRadiusRaw = 0,
            long trackingArcHeightPerUnitRaw = 0,
            long trackingArcBaseHeightRaw = 0,
            int totalHitCount = 0,
            int hitFilterKey = 0,
            int hitCooldownFrames = 0,
            int lastHitCollider = 0,
            int lastHitAllowedFrame = 0,
            long spawnPositionX = 0,
            long spawnPositionY = 0,
            long spawnPositionZ = 0,
            long distanceTravelledRaw = 0,
            long elapsedSecondsRaw = 0,
            ProjectileHitIdentityPolicy hitIdentityPolicy = ProjectileHitIdentityPolicy.Collider,
            byte[] hitFilterSnapshot = null,
            ProjectileMaxDistanceResponse maxDistanceResponse = ProjectileMaxDistanceResponse.Exit, int arrivedFrame = -1, int[] returnHitActorIds = null)
        {
            Id = id;
            OwnerId = ownerId;
            PositionX = positionX;
            PositionY = positionY;
            PositionZ = positionZ;
            DirectionX = directionX;
            DirectionY = directionY;
            DirectionZ = directionZ;
            SpeedRaw = speedRaw;
            LifetimeFramesLeft = lifetimeFramesLeft;
            DistanceLeftRaw = distanceLeftRaw;
            CollisionLayerMask = collisionLayerMask;
            IgnoreCollider = ignoreCollider;
            HalfExtentsX = halfExtentsX;
            HalfExtentsY = halfExtentsY;
            HalfExtentsZ = halfExtentsZ;
            HitsRemaining = hitsRemaining;
            HitPolicyKind = hitPolicyKind;
            HitPolicyParam = hitPolicyParam;
            TickIntervalFrames = tickIntervalFrames;
            NextTickFrame = nextTickFrame;
            TemplateId = templateId;
            LauncherActorId = launcherActorId;
            RootActorId = rootActorId;
            SpawnFrame = spawnFrame;
            ReturnAfterFrames = returnAfterFrames;
            ReturnSpeedRaw = returnSpeedRaw;
            ReturnStopDistanceRaw = returnStopDistanceRaw;
            IsReturning = isReturning;
            IsSuspended = isSuspended;
            PatternSlotIndex = patternSlotIndex;
            PatternSlotCount = patternSlotCount;
            TrackingTargetActorId = trackingTargetActorId;
            TrackingArcHeightRaw = trackingArcHeightRaw;
            TrackingArcDurationRaw = trackingArcDurationRaw;
            TrackingArcElapsedRaw = trackingArcElapsedRaw;
            TrackingArcStartYRaw = trackingArcStartYRaw;
            TrackingArcEndYRaw = trackingArcEndYRaw;
            HitActorIds = hitActorIds;
            TrackingArcDurationConfigured = trackingArcDurationConfigured;
            BounceSearchRadiusRaw = bounceSearchRadiusRaw;
            TrackingArcHeightPerUnitRaw = trackingArcHeightPerUnitRaw;
            TrackingArcBaseHeightRaw = trackingArcBaseHeightRaw;
            TotalHitCount = totalHitCount;
            HitFilterKey = hitFilterKey;
            HitCooldownFrames = hitCooldownFrames;
            LastHitCollider = lastHitCollider;
            LastHitAllowedFrame = lastHitAllowedFrame;
            SpawnPositionX = spawnPositionX;
            SpawnPositionY = spawnPositionY;
            SpawnPositionZ = spawnPositionZ;
            DistanceTravelledRaw = distanceTravelledRaw;
            ElapsedSecondsRaw = elapsedSecondsRaw;
            HitIdentityPolicy = hitIdentityPolicy;
            HitFilterSnapshot = hitFilterSnapshot;
            MaxDistanceResponse = maxDistanceResponse; ArrivedFrame = arrivedFrame; ReturnHitActorIds = returnHitActorIds;
        }
    }

}

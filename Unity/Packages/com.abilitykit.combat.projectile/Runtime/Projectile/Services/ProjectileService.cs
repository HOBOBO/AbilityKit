using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Pooling;
using AbilityKit.Core.Mathematics;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 持有投射物、区域与未来发射任务，由世界 System 使用确定性帧时间统一驱动。
    /// 回滚扩展按需捕获和恢复服务状态，不引入独立调度时钟。
    /// </summary>
    public sealed partial class ProjectileService : IProjectileService, IProjectileArrivalEventSource, IProjectilePendingNotifications, IAreaRollbackService, IAreaSpawnPreflight, IAreaSweepSpawnPreflight, IWorldInitializable, IRollbackStatePreflightProvider
    {
        private static readonly ObjectPool<List<ProjectileSpawnParams>> s_spawnListPool = Pools.GetPool(
            key: "ProjectileSpawnParamsList",
            createFunc: () => new List<ProjectileSpawnParams>(16),
            onRelease: list => list.Clear(),
            defaultCapacity: 16,
            maxSize: 256,
            collectionCheck: false);

        private readonly ProjectileWorld _world;
        private readonly AreaWorld _areas;

        private readonly List<ProjectileSpawnEvent> _spawnEvents = new List<ProjectileSpawnEvent>(32);
        private readonly List<ProjectileHitEvent> _hitEvents = new List<ProjectileHitEvent>(32);
        private readonly List<ProjectileArrivalEvent> _arrivalEvents = new List<ProjectileArrivalEvent>();
        private readonly List<ProjectileExitEvent> _exitEvents = new List<ProjectileExitEvent>(32);
        private readonly List<ProjectileTickEvent> _tickEvents = new List<ProjectileTickEvent>(32);

        private readonly List<AreaSpawnEvent> _areaSpawnEvents = new List<AreaSpawnEvent>(16);
        private readonly List<AreaEnterEvent> _areaEnterEvents = new List<AreaEnterEvent>(32);
        private readonly List<AreaStayEvent> _areaStayEvents = new List<AreaStayEvent>(32);
        private readonly List<AreaExitEvent> _areaExitEvents = new List<AreaExitEvent>(32);
        private readonly List<AreaExpireEvent> _areaExpireEvents = new List<AreaExpireEvent>(16);

        private readonly List<ScheduledEmit> _schedules = new List<ScheduledEmit>(16);
        private int _nextScheduleId = 1;

        /// <summary>
        /// 使用同一个碰撞服务的世界创建弹体和区域运行时；目标及恢复依赖在初始化时绑定。
        /// </summary>
        /// <exception cref="ArgumentNullException">未提供碰撞服务。</exception>
        public ProjectileService(ICollisionService collisions) : this(collisions, null)
        {
        }

        /// <summary>
        /// 创建服务，并使用当前世界显式安装的区域扫掠能力表。
        /// </summary>
        public ProjectileService(ICollisionService collisions, AreaSweepCatalog? sweepCatalog)
        {
            if (collisions == null) throw new ArgumentNullException(nameof(collisions));
            _world = new ProjectileWorld(collisions.World);
            _areas = new AreaWorld(collisions.World, sweepCatalog);
        }

        /// <summary>
        /// 绑定当前世界的目标、身份及可选恢复依赖；普通发射不要求安装调度恢复解析器。
        /// </summary>
        public void OnInit(IWorldResolver services)
        {
            if (services == null) return;
            if (services.TryResolve<IProjectileReturnTargetProvider>(out var provider) && provider != null)
            {
                _world.SetReturnTargetProvider(provider);
            }

            if (services.TryResolve<IProjectileTrackingTargetProvider>(out var trackingProvider) && trackingProvider != null)
            {
                _world.SetTrackingTargetProvider(trackingProvider);
                _areas.SetTrackingTargetProvider(trackingProvider);
            }

            if (services.TryResolve<IProjectileBounceTargetProvider>(out var bounceProvider) && bounceProvider != null)
            {
                _world.SetBounceTargetProvider(bounceProvider);
                if (!services.TryResolve<IProjectileTrackingTargetProvider>(out trackingProvider) || trackingProvider == null)
                    _world.SetTrackingTargetProvider(bounceProvider);
                if (trackingProvider == null) _areas.SetTrackingTargetProvider(bounceProvider);
            }
            if (services.TryResolve<IProjectileActorIdentityProvider>(out var identityProvider) && identityProvider != null)
                _world.SetActorIdentityProvider(identityProvider);
            if (services.TryResolve<IProjectileSchedulePatternResolver>(out var patternResolver))
                _schedulePatternResolver = patternResolver;
            if (services.TryResolve<IProjectileHitFilterResolver>(out var filterResolver) && filterResolver != null)
                _world.SetHitFilterResolver(filterResolver);
        }

        /// <summary>
        /// 当前活动弹体数量，包含暂停中的弹体，不包含区域或待发任务。
        /// </summary>
        public int ActiveCount => _world.ActiveCount;

        /// <summary>
        /// 返回全部临时通知数，不将尚未到期的发射任务计入帧完成检查。
        /// </summary>
        public int PendingNotificationCount => _spawnEvents.Count + _hitEvents.Count +
            _arrivalEvents.Count + _exitEvents.Count + _tickEvents.Count + _areaSpawnEvents.Count +
            _areaEnterEvents.Count + _areaStayEvents.Count + _areaExitEvents.Count + _areaExpireEvents.Count;

        /// <summary>
        /// 立即创建弹体并排入出生通知；通知帧为零，不覆盖生成参数中的弹体出生帧。
        /// </summary>
        public ProjectileId Spawn(in ProjectileSpawnParams p)
        {
            /*
             * 直接发射的出生通知使用零帧；只有调度执行路径在通知里写入实际发射帧。
             */
            var id = _world.Spawn(in p);
            _spawnEvents.Add(new ProjectileSpawnEvent(id, p.OwnerId, p.TemplateId, p.LauncherActorId, p.RootActorId, frame: 0, p.Position, p.Direction));
            return id;
        }

        /// <summary>
        /// 立即移除指定弹体，不排入退出通知；未找到时返回假。
        /// </summary>
        public bool Despawn(ProjectileId id) => _world.Despawn(id);

        /// <summary>
        /// 在步进所属线程复制当前活动阶段状态，不消费通知或改变模拟。
        /// </summary>
        public void CopyStageStates(List<ProjectileStageState> projectiles, List<AreaStageState> areas)
        {
            _world.CopyStageStates(projectiles ?? throw new ArgumentNullException(nameof(projectiles)));
            _areas.CopyStageStates(areas ?? throw new ArgumentNullException(nameof(areas)));
        }

        /// <summary>
        /// 查询活动弹体的只读状态；未找到时返回假并输出默认值，不消费通知。
        /// </summary>
        public bool TryGetRuntimeState(ProjectileId id, out ProjectileRuntimeState state) =>
            _world.TryGetRuntimeState(id, out state);

        /// <summary>
        /// 改写活动弹体的当前位置，不重算已走距离或推进模拟；未找到时返回假。
        /// </summary>
        public bool TrySetPosition(ProjectileId id, in Vec3 position) =>
            _world.TrySetPosition(id, in position);

        /// <summary>
        /// 解除活动弹体的暂停；弹体不存在或已记录出程到达帧时返回假。
        /// </summary>
        public bool ResumeSimulation(ProjectileId id) => _world.ResumeSimulation(id);

        /// <summary>
        /// 使用指定帧和原因移除弹体，成功时排入一条退出通知；不存在时返回假。
        /// </summary>
        public bool Despawn(ProjectileId id, int frame, ProjectileExitReason reason)
        {
            if (!_world.Despawn(id, frame, reason, out var exitEvent))
            {
                return false;
            }

            _exitEvents.Add(exitEvent);
            return true;
        }

       /// <summary>
       /// 按发射调度、区域检测、弹体推进的顺序处理调用方指定的帧。产生的通知按类别追加，不在此处消费。
       /// </summary>
       public void Tick(int frame, float fixedDeltaSeconds)
       {
           TickSchedules(frame);
           _areas.Tick(frame, _areaEnterEvents, _areaStayEvents, _areaExitEvents, _areaExpireEvents);
           _world.Tick(frame, fixedDeltaSeconds, _hitEvents, _exitEvents, _tickEvents, _arrivalEvents);
       }

        /// <summary>
        /// 创建区域并排入指定帧的出生通知；空间检测由正常步进执行。
        /// </summary>
        public AreaId SpawnArea(in AreaSpawnParams p, int frame)
        {
            return _areas.Spawn(in p, frame, _areaSpawnEvents);
        }

        /// <summary>
        /// 只读检查实际区域世界的形状查询和扫掠能力，不生成区域。
        /// </summary>
        public bool TryValidateAreaSpawn(OverlapShapeKind shapeKind, bool boundarySweep, out string rejection)
        {
            var failure = _areas.GetSpawnShapeRejection(shapeKind, boundarySweep);
            rejection = failure ?? string.Empty;
            return failure == null;
        }

        /// <summary>
        /// 不生成区域，仅检查能力安装、配置版本和查询形状。
        /// </summary>
        public bool TryValidateAreaSweep(AreaSweepDefinition definition, in OverlapShapeQuery shape, out string rejection)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            try
            {
                _areas.PrepareSweep(definition, in shape, false, 0);
                rejection = string.Empty;
                return true;
            }
            catch (InvalidOperationException exception)
            {
                rejection = exception.Message;
                return false;
            }
        }

        /// <summary>
        /// 按玩法路径移除活动区域并排入指定帧的到期通知；未找到时返回假。
        /// </summary>
        public bool DespawnArea(AreaId id, int frame)
        {
            return _areas.Despawn(id, frame, _areaExpireEvents);
        }

        /// <summary>
        /// 按标识检查区域是否仍然存在，不尝试获取或消费进入资格。
        /// </summary>
        public bool IsAreaActive(AreaId id) => _areas.IsActive(id);

        /// <summary>
        /// 静默撤销仍存在的区域，并移除该区域尚未交付的出生通知；不产生到期通知。
        /// </summary>
        public bool CancelArea(AreaId id)
        {
            if (!_areas.Cancel(id)) return false;
            for (var index = _areaSpawnEvents.Count - 1; index >= 0; index--)
            {
                if (_areaSpawnEvents[index].Area.Value == id.Value)
                    _areaSpawnEvents.RemoveAt(index);
            }
            return true;
        }

        /// <summary>
        /// 判断区域是否仍可接受进入；配置为首次进入即消费时会标记已消费，不检查目标身份。
        /// </summary>
        public bool TryConsumeAreaEnter(AreaId id) => _areas.TryConsumeEnter(id);

        /// <summary>
        /// 检查正目标标识和区域进入资格；分组区域对已占用目标拒绝重复接受，成功时按配置消费区域的进入资格。
        /// </summary>
        public bool TryAcceptAreaEnter(AreaId id, int targetActorId) => _areas.TryAcceptEnter(id, targetActorId);

        /// <summary>
        /// 将弹体出生通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainSpawnEvents(List<ProjectileSpawnEvent> results)
        {
            if (results == null) return;
            results.AddRange(_spawnEvents);
            _spawnEvents.Clear();
        }

        /// <summary>
        /// 将待处理的弹体出生通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekSpawnEvents(List<ProjectileSpawnEvent> results)
        {
            if (results == null) return;
            results.AddRange(_spawnEvents);
        }

        /// <summary>
        /// 注册使用固定模式的未来发射任务；注册时不立即构建弹体。
        /// </summary>
        /// <exception cref="ArgumentNullException">未提供发射模式。</exception>
        public ProjectileScheduleId ScheduleEmit(IProjectileSpawnPattern pattern, in ProjectileSpawnParams baseSpawn, in ProjectileScheduleParams schedule)
        {
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            return ScheduleEmit(pattern, patternProvider: null, in baseSpawn, in schedule);
        }

        /// <summary>
        /// 注册由提供器在到期步进时选择模式的任务；返回空模式时保留任务，不扣减剩余次数。
        /// </summary>
        /// <exception cref="ArgumentNullException">未提供模式提供器。</exception>
        public ProjectileScheduleId ScheduleEmit(IProjectileSpawnPatternProvider patternProvider, in ProjectileSpawnParams baseSpawn, in ProjectileScheduleParams schedule)
        {
            if (patternProvider == null) throw new ArgumentNullException(nameof(patternProvider));
            return ScheduleEmit(pattern: null, patternProvider: patternProvider, in baseSpawn, in schedule);
        }

        private ProjectileScheduleId ScheduleEmit(IProjectileSpawnPattern pattern, IProjectileSpawnPatternProvider patternProvider, in ProjectileSpawnParams baseSpawn, in ProjectileScheduleParams schedule)
        {
            var id = new ProjectileScheduleId(_nextScheduleId++);

            var interval = schedule.IntervalFrames;
            if (interval < 0) interval = 0;

            _schedules.Add(new ScheduledEmit(
                id: id,
                pattern: pattern,
                patternProvider: patternProvider,
                baseSpawn: baseSpawn,
                nextFrame: schedule.StartFrame,
                intervalFrames: interval,
                remaining: schedule.Count));

            return id;
        }

        /// <summary>
        /// 查询指定标识的发射任务是否仍在待执行列表中，不检查已发出的弹体。
        /// </summary>
        public bool HasSchedule(ProjectileScheduleId id)
        {
            for (int i = 0; i < _schedules.Count; i++)
            {
                if (_schedules[i].Id.Value == id.Value) return true;
            }

            return false;
        }

        /// <summary>
        /// 取消指定任务后续的发射，不移除已生成的弹体或已排入的通知；任务不存在时返回假。
        /// </summary>
        public bool CancelSchedule(ProjectileScheduleId id)
        {
            for (int i = 0; i < _schedules.Count; i++)
            {
                if (_schedules[i].Id.Value != id.Value) continue;
                RemoveScheduleAtSwapBack(i);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 对每个到期任务至多尝试一次发射，不按过期帧补发；本次发射成功构建后从当前帧计下一间隔。
        /// </summary>
        private void TickSchedules(int frame)
        {
            if (_schedules.Count == 0) return;

            for (int i = 0; i < _schedules.Count; i++)
            {
                var s = _schedules[i];
                if (frame < s.NextFrame) continue;

                var pattern = s.PatternProvider != null
                    ? s.PatternProvider.GetPattern(in s.BaseSpawn, frame)
                    : s.Pattern;
                if (pattern == null) continue;

                var list = s_spawnListPool.Get();
                try
                {
                    pattern.Build(in s.BaseSpawn, list);
                    for (int j = 0; j < list.Count; j++)
                    {
                        var spawn = list[j].WithSpawnFrame(frame);
                        var id = _world.Spawn(in spawn);
                        _spawnEvents.Add(new ProjectileSpawnEvent(id, spawn.OwnerId, spawn.TemplateId, spawn.LauncherActorId, spawn.RootActorId, frame, spawn.Position, spawn.Direction));
                    }
                }
                finally
                {
                    s_spawnListPool.Release(list);
                }

                if (s.Remaining > 0) s.Remaining--;

                if (s.Remaining == 0)
                {
                    RemoveScheduleAtSwapBack(i);
                    i--;
                    continue;
                }

                var interval = s.IntervalFrames;
                if (interval <= 0) interval = 1;
                s.NextFrame = frame + interval;
                _schedules[i] = s;
            }
        }

        private void RemoveScheduleAtSwapBack(int index)
        {
            var last = _schedules.Count - 1;
            if (index != last)
            {
                _schedules[index] = _schedules[last];
            }
            _schedules.RemoveAt(last);
        }

        /// <summary>
        /// 保存待发任务的模式来源、生成基参、下一次执行帧及剩余次数。
        /// </summary>
        private struct ScheduledEmit
        {
            public ProjectileScheduleId Id;
            public IProjectileSpawnPattern Pattern;
            public IProjectileSpawnPatternProvider PatternProvider;
            public ProjectileSpawnParams BaseSpawn;
            public int NextFrame;
            public int IntervalFrames;
            public int Remaining;

            public ScheduledEmit(ProjectileScheduleId id, IProjectileSpawnPattern pattern, IProjectileSpawnPatternProvider patternProvider, in ProjectileSpawnParams baseSpawn, int nextFrame, int intervalFrames, int remaining)
            {
                Id = id;
                Pattern = pattern;
                PatternProvider = patternProvider;
                BaseSpawn = baseSpawn;
                NextFrame = nextFrame;
                IntervalFrames = intervalFrames;
                Remaining = remaining;
            }
        }

        /// <summary>
        /// 将弹体命中通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainHitEvents(List<ProjectileHitEvent> results)
        {
            if (results == null) return;
            results.AddRange(_hitEvents);
            _hitEvents.Clear();
        }

        /// <summary>
        /// 将待处理的弹体命中通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekHitEvents(List<ProjectileHitEvent> results)
        {
            if (results == null) return;
            results.AddRange(_hitEvents);
        }

        /// <summary>
        /// 将弹体到达通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainArrivalEvents(List<ProjectileArrivalEvent> results)
        {
            if (results == null) return;
            results.AddRange(_arrivalEvents); _arrivalEvents.Clear();
        }

        /// <summary>
        /// 将弹体退出通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainExitEvents(List<ProjectileExitEvent> results)
        {
            if (results == null) return;
            results.AddRange(_exitEvents);
            _exitEvents.Clear();
        }

        /// <summary>
        /// 将待处理的弹体退出通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekExitEvents(List<ProjectileExitEvent> results)
        {
            if (results == null) return;
            results.AddRange(_exitEvents);
        }

        /// <summary>
        /// 将弹体周期通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainTickEvents(List<ProjectileTickEvent> results)
        {
            if (results == null) return;
            results.AddRange(_tickEvents);
            _tickEvents.Clear();
        }

        /// <summary>
        /// 将待处理的弹体周期通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekTickEvents(List<ProjectileTickEvent> results)
        {
            if (results == null) return;
            results.AddRange(_tickEvents);
        }

        /// <summary>
        /// 将区域出生通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainAreaSpawnEvents(List<AreaSpawnEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaSpawnEvents);
            _areaSpawnEvents.Clear();
        }

        /// <summary>
        /// 将待处理的区域出生通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekAreaSpawnEvents(List<AreaSpawnEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaSpawnEvents);
        }

        /// <summary>
        /// 将区域进入通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainAreaEnterEvents(List<AreaEnterEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaEnterEvents);
            _areaEnterEvents.Clear();
        }

        /// <summary>
        /// 将待处理的区域进入通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekAreaEnterEvents(List<AreaEnterEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaEnterEvents);
        }

        /// <summary>
        /// 将区域停留通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainAreaStayEvents(List<AreaStayEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaStayEvents);
            _areaStayEvents.Clear();
        }

        /// <summary>
        /// 将待处理的区域停留通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekAreaStayEvents(List<AreaStayEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaStayEvents);
        }

        /// <summary>
        /// 将区域离开通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainAreaExitEvents(List<AreaExitEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaExitEvents);
            _areaExitEvents.Clear();
        }

        /// <summary>
        /// 将待处理的区域离开通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekAreaExitEvents(List<AreaExitEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaExitEvents);
        }

        /// <summary>
        /// 将区域到期通知追加到结果列表并清空源队列；传入空引用时不消费。
        /// </summary>
        public void DrainAreaExpireEvents(List<AreaExpireEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaExpireEvents);
            _areaExpireEvents.Clear();
        }

        /// <summary>
        /// 将待处理的区域到期通知追加到结果列表，不消费源队列；传入空引用时无操作。
        /// </summary>
        public void PeekAreaExpireEvents(List<AreaExpireEvent> results)
        {
            if (results == null) return;
            results.AddRange(_areaExpireEvents);
        }

        /// <summary>
        /// 清空尚未交付的通知和未来发射任务；不在此处逐一移除活动弹体或区域，也不生成退出通知。
        /// </summary>
        public void Dispose()
        {
            _spawnEvents.Clear();
            _hitEvents.Clear();
            _exitEvents.Clear();
            _arrivalEvents.Clear();
            _tickEvents.Clear();

            _areaSpawnEvents.Clear();
            _areaEnterEvents.Clear();
            _areaStayEvents.Clear();
            _areaExitEvents.Clear();
            _areaExpireEvents.Clear();

            _schedules.Clear();
        }
    }

}

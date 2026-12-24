using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Logging;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.Collision;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Triggering.Blackboard;

namespace AbilityKit.Demo.Moba.Systems.EntityManager
{
    /// <summary>
    /// 在确认门限满足后，按每轮 ActorId 升序消费移除请求；派生请求最多继续处理八轮。
    /// 普通运行与回滚重演使用相同顺序，不依赖 Entitas 对象枚举顺序。
    /// </summary>
    [WorldSystem(order: MobaSystemOrder.ActorDespawnCleanup, Phase = WorldSystemPhase.PostExecute)]
    public sealed class MobaActorDespawnCleanupSystem : WorldSystemBase
    {
        private MobaAuthorityFrameService _authority;
        private IFrameTime _time;
        private MobaActorRegistry _registry;
        private MobaEntityManager _entities;
        private MobaActorSpawnSnapshotService _spawnSnapshots;
        private MobaActorDespawnSnapshotService _despawnSnapshots;
        private MobaProjectileLinkService _projectileLinks;
        private IProjectileService _projectiles;
        private MobaSkillCastRuntimeService _skillRuntimes;
        private MobaExecutionContextRegistry _executionContexts;
        private MobaSummonService _summons;
        private MobaBrainService _brains;
        private SkillCastCoordinator _skills;
        private MobaSkillLoadoutService _skillLoadouts;
        private MobaSkillSlotCandidateService _slotCandidates;
        private MobaSkillParamModifierService _skillModifiers;
        private MobaEffectiveTagQueryService _effectiveTags;
        private MobaCombatActivityService _combatActivity;
        private MobaUnitDeathSubscriber _unitDeaths;
        private MobaShieldService _shields;
        private MobaBuffService _buffs;
        private MobaTriggerPlanSubscriptionService _triggerSubscriptions;

        private global::Entitas.IGroup<global::ActorEntity> _group;
        private readonly System.Collections.Generic.List<MobaProjectileLinkDiagnostics> _projectileDiagnostics =
            new System.Collections.Generic.List<MobaProjectileLinkDiagnostics>(32);
        private readonly System.Collections.Generic.List<(global::ActorEntity Entity, int ActorId, int CreationIndex, int Index)> _cleanupCandidates =
            new System.Collections.Generic.List<(global::ActorEntity, int, int, int)>(32);
        private static readonly System.Comparison<(global::ActorEntity Entity, int ActorId, int CreationIndex, int Index)> CleanupCandidateComparison =
            CompareCleanupCandidates;

        /// <summary>
        /// 使用世界上下文和服务解析器创建清理系统，由正式 System 树统一驱动。
        /// </summary>
        public MobaActorDespawnCleanupSystem(global::Entitas.IContexts contexts, IWorldResolver services)
            : base(contexts, services)
        {
        }

        protected override void OnInit()
        {
            Services.TryResolve(out _authority);
            Services.TryResolve(out _time);
            Services.TryResolve(out _registry);
            Services.TryResolve(out _entities);
            Services.TryResolve(out _spawnSnapshots);
            Services.TryResolve(out _despawnSnapshots);
            Services.TryResolve(out _projectileLinks);
            Services.TryResolve(out _projectiles);
            Services.TryResolve(out _skillRuntimes);
            Services.TryResolve(out _executionContexts);
            Services.TryResolve(out _summons);
            Services.TryResolve(out _brains);
            Services.TryResolve(out _skills);
            Services.TryResolve(out _skillLoadouts);
            Services.TryResolve(out _slotCandidates);
            Services.TryResolve(out _skillModifiers);
            Services.TryResolve(out _effectiveTags);
            Services.TryResolve(out _combatActivity);
            Services.TryResolve(out _unitDeaths);
            Services.TryResolve(out _shields);
            Services.TryResolve(out _buffs);
            Services.TryResolve(out _triggerSubscriptions);
            _group = Contexts.Actor().GetGroup(ActorMatcher.ActorDespawnRequest);
        }

        protected override void OnExecute()
        {
            if (_group == null) return;

            if (_registry != null && _brains != null && _authority != null && _authority.TryGetRestoreFloor(out var floor))
            {
                Services.TryResolve<MobaLocomotionRuntimeService>(out var locomotion);
                _registry.ReclaimExpiredActors(floor.Value, _brains, locomotion);
            }

            if (!TryGetConfirmedFrame(out var confirmed))
            {
                throw new System.InvalidOperationException("MobaActorDespawnCleanupSystem requires authority or frame time before cleaning actor despawn requests.");
            }

            /*
             * 退场事实属于当前模拟帧；确认帧只决定请求何时可清理。
             * 两者在预测客户端不同，不能把确认水位写回业务请求帧。
             */
            SweepExitedProjectiles(_time != null ? _time.Frame.Value : _authority.PredictedFrame.Value);

            const int maxPasses = 8;

            for (int pass = 0; pass < maxPasses; pass++)
            {
                var processed = DrainReadyRequests(confirmed);
                if (processed == 0) break;
            }
        }

        private void SweepExitedProjectiles(int frame)
        {
            if (_projectileLinks == null || _projectiles == null || _registry == null) return;

            _projectileDiagnostics.Clear();
            _projectileLinks.CopyDiagnosticsTo(_projectileDiagnostics);
            for (var i = 0; i < _projectileDiagnostics.Count; i++)
            {
                var link = _projectileDiagnostics[i];
                if (link.ActorId <= 0 || link.ProjectileId.Value <= 0 ||
                    _projectiles.TryGetRuntimeState(link.ProjectileId, out _)) continue;
                if (!_registry.TryGetRegistered(link.ActorId, out var entity) || entity == null) continue;
                /*
                 * 已有请求保留首次事实与确认门限，等待下方统一清理。
                 * 重复扫描不能随预测推进不断延后清理资格。
                 */
                if (entity.hasActorDespawnRequest) continue;

                ActorLifecycleRequests.RequestDespawn(
                    entity,
                    frame,
                    ActorDespawnReason.ProjectileHitOrExit,
                    link.Source.SourceActorId,
                    link.Source.SourceContextId);
            }
        }

        private int DrainReadyRequests(int confirmed)
        {
            var entities = _group.GetEntities();
            if (entities == null || entities.Length == 0) return 0;

            try
            {
                /*
                 * 只排序本轮已到确认门限的候选副本，不改写 Entitas 缓存数组。
                 * 清理回调产生的请求留给后续轮；无有效身份的异常候选排在末尾，保持原相对顺序。
                 */
                for (var i = 0; i < entities.Length; i++)
                {
                    var entity = entities[i];
                    if (entity == null || !entity.isEnabled || !entity.hasActorDespawnRequest ||
                        !IsReadyToDespawn(entity, confirmed)) continue;

                    _cleanupCandidates.Add((entity, entity.hasActorId ? entity.actorId.Value : 0, entity.creationIndex, i));
                }
                _cleanupCandidates.Sort(CleanupCandidateComparison);

                var processed = 0;
                for (var i = 0; i < _cleanupCandidates.Count; i++)
                {
                    var candidate = _cleanupCandidates[i];
                    var entity = candidate.Entity;
                    /*
                     * 前序清理可能移除后续候选，甚至让池对象用于新实体；新身份不能借用本轮位置。
                     * 创建序号仅用于检测引用失效，不参与业务排序，也不写入回滚快照。
                     */
                    if (!entity.isEnabled || entity.creationIndex != candidate.CreationIndex ||
                        (entity.hasActorId ? entity.actorId.Value : 0) != candidate.ActorId ||
                        !entity.hasActorDespawnRequest) continue;

                    var request = entity.actorDespawnRequest;
                    if (!IsReadyToDespawn(entity, confirmed)) continue;

                    entity.RemoveActorDespawnRequest();
                    CleanupActor(entity, request);
                    processed++;
                }

                return processed;
            }
            finally
            {
                _cleanupCandidates.Clear();
            }
        }

        private static int CompareCleanupCandidates(
            (global::ActorEntity Entity, int ActorId, int CreationIndex, int Index) left,
            (global::ActorEntity Entity, int ActorId, int CreationIndex, int Index) right)
        {
            var leftValid = left.ActorId > 0;
            var rightValid = right.ActorId > 0;
            if (leftValid != rightValid) return leftValid ? -1 : 1;
            if (leftValid)
            {
                var order = left.ActorId.CompareTo(right.ActorId);
                if (order != 0) return order;
            }

            return left.Index.CompareTo(right.Index);
        }

        private bool IsReadyToDespawn(global::ActorEntity entity, int confirmed)
        {
            var request = entity.actorDespawnRequest;
            if (_registry != null && _registry.IsRetainedShell(entity)) return false;
            return confirmed >= request.MinConfirmedFrame ||
                   request.Reason == ActorDespawnReason.SummonTimeout && _summons?.CanRetainExpired(entity) == true;
        }

        private void CleanupActor(global::ActorEntity entity, ActorDespawnRequestComponent request)
        {
            var actorId = entity.hasActorId ? entity.actorId.Value : 0;
            if (actorId <= 0)
            {
                TryDestroy(entity, 0, request.Reason);
                return;
            }

            var isLinkedProjectile = request.Reason == ActorDespawnReason.ProjectileHitOrExit ||
                (_projectileLinks != null &&
                _projectileLinks.TryGetProjectileId(actorId, out _));
            CleanupProjectile(actorId, request);
            _triggerSubscriptions?.StopActorBindings(entity);
            if (Services.TryResolve<MobaPathFollowingRuntimeService>(out var path)) path.Remove(actorId);
            var retainExpired = !isLinkedProjectile && request.Reason == ActorDespawnReason.SummonTimeout &&
                                _summons?.CanRetainExpired(entity) == true;
            if (!retainExpired) _brains?.DeactivateBrain(entity);
            else
            {
                if (Services.TryResolve<MobaLocomotionRuntimeService>(out var locomotion)) locomotion.Remove(actorId);
                ReleaseCollision(entity);
            }
            ReclaimActorState(actorId, ToExecutionEndReason(request.Reason));

            // Projectile actors may carry the generic summon metadata used by the
            // actor construction path, but their lifetime is owned by the
            // projectile link.  Letting the summon service consume the request
            // leaves the cannon entity registered after projectile exit.
            if (entity.hasSummonMeta && _summons != null && !isLinkedProjectile)
            {
                if (_summons.ExecuteRequestedDespawn(actorId, ToSummonReason(request.Reason)))
                {
                    /*
                     * 到期保留的是供回滚重绑的壳体，不是活跃 Actor 的黑板。
                     * 回退到到期前时，由既有的黑板成员快照恢复其内容。
                     */
                    ReleaseActorBlackboard(actorId);
                    return;
                }
            }

            _despawnSnapshots?.Enqueue(actorId, (byte)request.Reason);
            new MobaActorSpawnRegistrar(_registry, _entities).Unregister(
                actorId,
                out _,
                publishDespawn: true);
            var replaced = request.Reason == ActorDespawnReason.HeroReplaced && request.SourceActorId != actorId &&
                _registry != null && _registry.TryGet(request.SourceActorId, out var successor) && successor.hasSkillLoadout &&
                entity.hasSkillLoadout && _time != null;
            TryDestroy(entity, actorId, request.Reason);
            if (replaced) _registry.RecordReplacedActor(actorId, entity, _time.Frame.Value, _executionContexts);
            ReleaseActorBlackboard(actorId);
        }

        private void ReleaseActorBlackboard(int actorId)
        {
            if (Services.TryResolve<IOwnerBlackboardStore>(out var blackboards)) blackboards.Release(actorId);
        }

        private void ReclaimActorState(int actorId, MobaExecutionEndReason reason)
        {
            _buffs?.EndAllForActor(actorId, reason);
            _skills?.RemoveActor(actorId);
            _skillLoadouts?.RemoveActor(actorId);
            _slotCandidates?.RemoveActor(actorId);
            _skillModifiers?.ClearActor(actorId);
            _effectiveTags?.RemoveActor(actorId);
            _combatActivity?.RemoveActor(actorId);
            _unitDeaths?.NotifyRemoved(actorId);
            _shields?.RemoveActor(actorId);
        }

        private void CleanupProjectile(int actorId, ActorDespawnRequestComponent request)
        {
            if (_projectileLinks == null) return;

            if (_projectileLinks.TryGetProjectileId(actorId, out var projectileId))
            {
                // A projectile can exit before the pending actor-spawn snapshot is
                // emitted. Remove that unsent entry so rollback cannot restore a
                // publication for an actor that no longer exists.
                _spawnSnapshots?.CancelPendingActorSpawn(actorId);
                EndProjectileContext(projectileId, request.Reason);
                ReleaseSkillRuntime(projectileId);
                _projectileLinks.UnlinkByActorId(actorId);
            }

            CleanupProjectileLauncher(actorId, request.Reason);
        }

        private void CleanupProjectileLauncher(int launcherActorId, ActorDespawnReason reason)
        {
            if (_projectileLinks == null) return;

            if (_projectileLinks.TryGetLauncherSource(launcherActorId, out var source)
                && source.SourceContextId != 0L
                && _executionContexts != null)
            {
                try
                {
                    _executionContexts.End(source.SourceContextId, (int)ToExecutionEndReason(reason), ResolveFrameOrDefault());
                }
                catch (System.Exception ex)
                {
                    Log.Exception(ex, $"[MobaActorDespawnCleanupSystem] End projectile launcher context failed (launcherActorId={launcherActorId}, sourceContextId={source.SourceContextId})");
                }
            }

            if (_skillRuntimes != null
                && _projectileLinks.TryConsumeLauncherRetain(launcherActorId, out var retainHandle))
            {
                try
                {
                    _skillRuntimes.ReleaseChild(in retainHandle);
                }
                catch (System.Exception ex)
                {
                    Log.Exception(ex, $"[MobaActorDespawnCleanupSystem] Release projectile launcher retain failed (launcherActorId={launcherActorId})");
                }
            }

            _projectileLinks.UnlinkLauncher(launcherActorId);
        }

        private void EndProjectileContext(ProjectileId projectileId, ActorDespawnReason reason)
        {
            if (_executionContexts == null || _projectileLinks == null) return;
            if (!_projectileLinks.TryGetSource(projectileId, out var source)) return;
            if (source.SourceContextId == 0L) return;

            try
            {
                _executionContexts.End(source.SourceContextId, (int)ToExecutionEndReason(reason), ResolveFrameOrDefault());
            }
            catch (System.Exception ex)
            {
                Log.Exception(ex, $"[MobaActorDespawnCleanupSystem] End projectile context failed (projectileId={projectileId.Value}, sourceContextId={source.SourceContextId})");
            }
        }

        private int ResolveFrameOrDefault()
        {
            return TryGetConfirmedFrame(out var frame) ? frame : 0;
        }

        private void ReleaseSkillRuntime(ProjectileId projectileId)
        {
            if (_skillRuntimes == null || _projectileLinks == null) return;
            if (!_projectileLinks.TryConsumeRetain(projectileId, out var retainHandle)) return;

            try
            {
                _skillRuntimes.ReleaseChild(in retainHandle);
            }
            catch (System.Exception ex)
            {
                Log.Exception(ex, $"[MobaActorDespawnCleanupSystem] Release skill runtime retain failed (projectileId={projectileId.Value})");
            }
        }

        private void ReleaseCollision(global::ActorEntity entity)
        {
            if (!entity.hasCollisionId || !Services.TryResolve<ICollisionService>(out var collisions)) return;
            collisions.World.Remove(entity.collisionId.Value);
            entity.RemoveCollisionId();
        }

        private void TryDestroy(global::ActorEntity entity, int actorId, ActorDespawnReason reason)
        {
            try
            {
                ReleaseCollision(entity);
                if (entity.hasActorStateMachine)
                {
                    entity.RemoveActorStateMachine();
                }
                if (entity.hasCharacterHfsm)
                {
                    entity.RemoveAndDisposeCharacterHfsm();
                }

                entity.Destroy();
            }
            catch (System.Exception ex)
            {
                Log.Exception(ex, $"[MobaActorDespawnCleanupSystem] destroy actor failed (actorId={actorId}, reason={reason})");
            }
        }

        private bool TryGetConfirmedFrame(out int frame)
        {
            frame = 0;
            try
            {
                if (_authority != null)
                {
                    frame = _authority.ConfirmedFrame.Value;
                    return true;
                }

                if (_time != null)
                {
                    frame = _time.Frame.Value;
                    return true;
                }
            }
            catch (System.Exception ex)
            {
                Log.Exception(ex, "[MobaActorDespawnCleanupSystem] resolve confirmed frame failed");
                return false;
            }

            return false;
        }

        private static AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason ToSummonReason(ActorDespawnReason reason)
        {
            switch (reason)
            {
                case ActorDespawnReason.SummonTimeout:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.Timeout;
                case ActorDespawnReason.SummonOwnerDead:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.OwnerDead;
                case ActorDespawnReason.SummonReplacedByLimit:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.ReplacedByLimit;
                case ActorDespawnReason.SummonManualRemove:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.ManualRemove;
                case ActorDespawnReason.SummonKilled:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.Killed;
                case ActorDespawnReason.SceneCleanup:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.SceneCleanup;
                default:
                    return AbilityKit.Demo.Moba.Events.Summon.SummonDespawnReason.None;
            }
        }

        private static MobaExecutionEndReason ToExecutionEndReason(ActorDespawnReason reason)
        {
            switch (reason)
            {
                case ActorDespawnReason.HeroReplaced:
                case ActorDespawnReason.SummonReplacedByLimit:
                    return MobaExecutionEndReason.Replaced;
                case ActorDespawnReason.SummonOwnerDead:
                case ActorDespawnReason.SummonKilled:
                    return MobaExecutionEndReason.Dead;
                case ActorDespawnReason.SummonManualRemove:
                    return MobaExecutionEndReason.Dispelled;
                case ActorDespawnReason.SceneCleanup:
                case ActorDespawnReason.RollbackCleanup:
                    return MobaExecutionEndReason.Cancelled;
                default:
                    return MobaExecutionEndReason.Completed;
            }
        }
    }
}

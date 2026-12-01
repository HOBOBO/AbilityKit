using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Pooling;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Triggering.Blackboard;

namespace AbilityKit.Demo.Moba.Services.Passive
{
    /// <summary>
    /// 被动技能生命周期服务：集中维护被动技能的运行时 listener、source context 和常驻触发器计划。
    /// </summary>
    [WorldService(typeof(MobaPassiveSkillLifecycleService))]
    public sealed class MobaPassiveSkillLifecycleService : IService, IMobaOwnerBoundTriggerGate, IMobaOwnerBoundTriggerExecutionSourceProvider, IMobaOwnerKeySource
    {
        private static readonly ObjectPool<HashSet<long>> s_ownerKeySetPool = Pools.GetPool(
            createFunc: () => new HashSet<long>(),
            onRelease: set => set.Clear(),
            defaultCapacity: 32,
            maxSize: 512,
            collectionCheck: false);

        private static readonly ObjectPool<HashSet<int>> s_passiveSkillIdSetPool = Pools.GetPool(
            createFunc: () => new HashSet<int>(),
            onRelease: set => set.Clear(),
            defaultCapacity: 16,
            maxSize: 256,
            collectionCheck: false);

        private static readonly ObjectPool<Dictionary<int, long>> s_ownerKeyByPassiveSkillIdPool = Pools.GetPool(
            createFunc: () => new Dictionary<int, long>(),
            onRelease: dictionary => dictionary.Clear(),
            defaultCapacity: 16,
            maxSize: 256,
            collectionCheck: false);

        private readonly MobaConfigDatabase _configs;
        private readonly MobaExecutionContextRegistry _executionContexts;
        private readonly IFrameTime _frameTime;
        private readonly MobaTriggerIntervalContinuousService _continuousProcesses;
        [WorldInject] private IOwnerBlackboardStore _ownerBlackboards = null;
        private readonly Dictionary<int, HashSet<long>> _ownerKeysByActor = new Dictionary<int, HashSet<long>>();
        private readonly Dictionary<long, PassiveOwnerBinding> _passiveByOwnerKey = new Dictionary<long, PassiveOwnerBinding>();
        private readonly Dictionary<int, (global::ActorEntity Actor, Entitas.EntityComponentReplaced Handler)> _rollbackRebindActors =
            new Dictionary<int, (global::ActorEntity, Entitas.EntityComponentReplaced)>();

        public MobaPassiveSkillLifecycleService(
            MobaConfigDatabase configs,
            MobaExecutionContextRegistry executionContexts,
            IFrameTime frameTime = null,
            MobaTriggerIntervalContinuousService continuousProcesses = null)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _executionContexts = executionContexts ?? throw new ArgumentNullException(nameof(executionContexts));
            _frameTime = frameTime;
            _continuousProcesses = continuousProcesses;
        }

        /// <summary>
        /// 根据角色当前 SkillLoadout 同步被动运行时；新增被动创建 source context，移除被动取消 owner-bound 触发器。
        /// </summary>
        public void SyncActorPassives(global::ActorEntity entity, int frame)
        {
            SyncActorPassives(entity, frame, preserveIntervals: false);
        }

        internal void SyncActorPassivesAfterRollbackRebind(global::ActorEntity entity, int frame)
        {
            SyncActorPassives(entity, frame, preserveIntervals: true);
        }

        /// <summary>
        /// 独立候选的被动绑定截面，不跨世界持有运行时对象。
        /// </summary>
        internal readonly struct LocalPassiveBinding
        {
            internal readonly int SkillId, Level, CooldownDurationMs, ConfiguredCooldownMs;
            internal readonly long Owner, CooldownEndTimeMs;
            internal readonly int[] TriggerIds, ProcessIds;
            internal readonly BlackboardSnapshot Blackboard;

            internal LocalPassiveBinding(PassiveSkillRuntime runtime, long owner, PassiveSkillMO config,
                BlackboardSnapshot blackboard)
            {
                SkillId = runtime.PassiveSkillId;
                Level = runtime.Level;
                CooldownDurationMs = runtime.CooldownDurationMs;
                CooldownEndTimeMs = runtime.CooldownEndTimeMs;
                ConfiguredCooldownMs = config.CooldownMs;
                Owner = owner;
                TriggerIds = config.TriggerIds?.ToArray() ?? Array.Empty<int>();
                ProcessIds = config.ContinuousProcessIds?.ToArray() ?? Array.Empty<int>();
                Blackboard = blackboard;
            }
        }

        /// <summary>
        /// 只捕获与当前装配、监听和计划一一对应的存活被动根。角色代际由名单截面验证。
        /// </summary>
        internal LocalPassiveBinding[] CaptureLocalBindings(global::ActorEntity actor, int tick)
        {
            var runtimes = IndexLocalLoadout(actor);
            var listeners = actor.hasPassiveSkillTriggerListeners ? actor.passiveSkillTriggerListeners.Active : null;
            var result = new List<LocalPassiveBinding>(runtimes.Count);
            var owners = new HashSet<long>();
            var actorId = actor.actorId.Value;
            var plans = actor.hasOngoingTriggerPlans ? actor.ongoingTriggerPlans.Active : null;
            if (listeners != null)
            {
                foreach (var listener in listeners)
                {
                    if (listener == null || !runtimes.Remove(listener.PassiveSkillId, out var runtime) ||
                        !owners.Add(listener.SourceContextId) ||
                        !_passiveByOwnerKey.TryGetValue(listener.SourceContextId, out var binding) ||
                        binding.ActorId != actorId || binding.PassiveSkillId != listener.PassiveSkillId ||
                        !ReferenceEquals(runtime, binding.Runtime))
                        throw new InvalidOperationException($"角色 {actorId} 的被动监听不能唯一绑定。");
                    ValidateLocalRoot(actorId, listener.PassiveSkillId, listener.SourceContextId, tick);
                    var triggers = binding.PassiveSkill.TriggerIds ?? Array.Empty<int>();
                    var matching = plans?.Where(plan => plan != null && plan.OwnerKey == listener.SourceContextId).ToArray()
                        ?? Array.Empty<OngoingTriggerPlanEntry>();
                    if (triggers.Count == 0 ? matching.Length != 0 : matching.Length != 1 ||
                        !triggers.SequenceEqual(matching[0].TriggerIds ?? Array.Empty<int>()))
                        throw new InvalidOperationException($"角色 {actorId} 的被动触发计划与装配不符。");
                    if (!(_ownerBlackboards is IOwnerBlackboardSnapshotStore store))
                        throw new InvalidOperationException("世界缺少类型化 owner 黑板能力。");
                    if (!store.TryCaptureSnapshot(listener.SourceContextId, out var blackboard, out var error) || blackboard == null)
                        throw new InvalidOperationException($"被动 owner {listener.SourceContextId} 的黑板无法捕获：{error}");
                    result.Add(new LocalPassiveBinding(runtime, listener.SourceContextId, binding.PassiveSkill, blackboard));
                }
            }

            var previous = GetPreviousOwnerKeys(actorId);
            if (runtimes.Count != 0 || (previous?.Count ?? 0) != owners.Count ||
                previous?.SetEquals(owners) == false || plans?.Any(plan => plan == null || !owners.Contains(plan.OwnerKey)) == true)
                throw new InvalidOperationException($"角色 {actorId} 的被动绑定或计划不完整：未绑定技能 [{string.Join(",", runtimes.Keys)}]，" +
                    $"监听 {owners.Count}，已登记 owner {previous?.Count ?? 0}，计划 {plans?.Count ?? 0}。");
            return result.ToArray();
        }

        /// <summary>
        /// 仅在私有空候选中绑定已导入的根节点；不创建新根，不走准入或重放旧事件。
        /// </summary>
        internal void RestoreLocalBindings(global::ActorEntity actor, int tick, IReadOnlyList<LocalPassiveBinding> entries)
        {
            var runtimes = IndexLocalLoadout(actor);
            var actorId = actor.actorId.Value;
            if (runtimes.Count != entries.Count || GetPreviousOwnerKeys(actorId) != null ||
                (actor.hasPassiveSkillTriggerListeners && actor.passiveSkillTriggerListeners.Active?.Count > 0) ||
                (actor.hasOngoingTriggerPlans && actor.ongoingTriggerPlans.Active?.Count > 0))
                throw new InvalidOperationException($"候选角色 {actorId} 的被动装配或初始绑定不匹配。");
            if (entries.Count == 0) return;
            if (!(_ownerBlackboards is IOwnerBlackboardSnapshotStore store))
                throw new InvalidOperationException("候选缺少类型化 owner 黑板能力。");

            var skills = new HashSet<int>();
            var owners = new HashSet<long>();
            foreach (var entry in entries)
            {
                if (!skills.Add(entry.SkillId) || !runtimes.TryGetValue(entry.SkillId, out var runtime) || runtime.Level != entry.Level ||
                    !owners.Add(entry.Owner) || _passiveByOwnerKey.ContainsKey(entry.Owner) ||
                    store.TryGet(entry.Owner, out _) || entry.Blackboard?.OwnerKey != entry.Owner ||
                    !_configs.TryGetPassiveSkill(entry.SkillId, out var config) || config == null ||
                    config.CooldownMs != entry.ConfiguredCooldownMs ||
                    !(config.TriggerIds ?? Array.Empty<int>()).SequenceEqual(entry.TriggerIds) ||
                    !(config.ContinuousProcessIds ?? Array.Empty<int>()).SequenceEqual(entry.ProcessIds))
                    throw new InvalidOperationException($"候选角色 {actorId} 的被动装配、owner 或配置不匹配。");
                ValidateLocalRoot(actorId, entry.SkillId, entry.Owner, tick);
            }

            var acquired = new List<long>(entries.Count);
            try
            {
                foreach (var entry in entries)
                {
                    store.Acquire(entry.Owner);
                    acquired.Add(entry.Owner);
                    if (!store.TryRestoreSnapshot(entry.Owner, entry.Blackboard, out var error))
                        throw new InvalidOperationException($"候选被动 owner {entry.Owner} 的黑板恢复失败：{error}");
                }
            }
            catch
            {
                foreach (var owner in acquired) store.Release(owner);
                throw;
            }

            var listeners = EnsureListenerContainer(actor);
            foreach (var entry in entries)
            {
                var runtime = runtimes[entry.SkillId];
                runtime.CooldownDurationMs = entry.CooldownDurationMs;
                runtime.CooldownEndTimeMs = entry.CooldownEndTimeMs;
                listeners.Add(new PassiveSkillTriggerListenerRuntime { PassiveSkillId = entry.SkillId, SourceContextId = entry.Owner });
            }

            SyncOngoingTriggerPlans(actor, listeners, tick, preserveIntervals: true);
            MarkRollbackRebind(actor);
        }

        private static Dictionary<int, PassiveSkillRuntime> IndexLocalLoadout(global::ActorEntity actor)
        {
            var result = new Dictionary<int, PassiveSkillRuntime>();
            foreach (var runtime in actor.skillLoadout.PassiveSkills ?? Array.Empty<PassiveSkillRuntime>())
                if (runtime == null || runtime.PassiveSkillId <= 0 || !result.TryAdd(runtime.PassiveSkillId, runtime))
                    throw new InvalidOperationException($"角色 {actor.actorId.Value} 的被动装配不能唯一绑定。");
            return result;
        }

        private void ValidateLocalRoot(int actorId, int skillId, long owner, int tick)
        {
            if (!_executionContexts.TryGet(owner, out var root) || root.IsEnded || root.CreatedFrame > tick ||
                root.Kind != MobaExecutionKind.PassiveActivation || root.ConfigId != skillId ||
                root.SourceActorId != actorId || root.TargetActorId != actorId || root.ParentContextId != 0 ||
                root.RootContextId != owner || root.OwnerContextId != owner)
                throw new InvalidOperationException($"被动 owner {owner} 不匹配角色 {actorId} 的存活激活根。");
        }

        internal void MarkRollbackRebind(global::ActorEntity actor)
        {
            if (actor == null || !actor.hasActorId || !actor.hasSkillLoadout) return;
            var actorId = actor.actorId.Value;
            ConsumeRollbackRebind(actorId);
            // A subsequent real replacement must win even before the reactive system runs.
            Entitas.EntityComponentReplaced handler = (entity, index, previous, current) =>
            {
                if (index == global::ActorComponentsLookup.SkillLoadout) ConsumeRollbackRebind(actorId);
            };
            actor.OnComponentReplaced += handler;
            _rollbackRebindActors.Add(actorId, (actor, handler));
        }

        internal bool ConsumeRollbackRebind(int actorId)
        {
            if (!_rollbackRebindActors.TryGetValue(actorId, out var pending)) return false;
            pending.Actor.OnComponentReplaced -= pending.Handler;
            _rollbackRebindActors.Remove(actorId);
            return true;
        }

        private void SyncActorPassives(global::ActorEntity entity, int frame, bool preserveIntervals)
        {
            if (entity == null) return;
            if (!entity.hasActorId || !entity.hasSkillLoadout) return;

            var listeners = EnsureListenerContainer(entity);
            if (listeners == null) return;

            SyncListeners(entity, listeners, frame);
            SyncOngoingTriggerPlans(entity, listeners, frame, preserveIntervals);
        }

        /// <summary>
        /// 卸载指定角色的全部被动运行时，并清理被动创建的 execution context 与触发器计划。
        /// </summary>
        public void UnregisterActor(global::ActorEntity entity, int frame)
        {
            if (entity == null) return;

            var actorId = entity.hasActorId ? entity.actorId.Value : 0;
            ConsumeRollbackRebind(actorId);
            RemoveOngoingTriggerPlansByOwnerKeys(entity, GetPreviousOwnerKeys(actorId));
            ForgetPreviousOwnerKeys(actorId);
            RemoveAllListeners(entity, frame);
        }

        /// <summary>
        /// 世界关闭时结束仍由本服务持有的 passive root，并释放池化 ownerKey 集合。
        /// </summary>
        public void ReleaseAllOwnedPassiveContexts(int frame = 0)
        {
            foreach (var pending in _rollbackRebindActors.Values)
                pending.Actor.OnComponentReplaced -= pending.Handler;
            _rollbackRebindActors.Clear();
            if (_ownerKeysByActor.Count > 0)
            {
                var ownedContextIds = s_ownerKeySetPool.Get();
                try
                {
                    foreach (var kv in _ownerKeysByActor)
                    {
                        var actorOwnedContextIds = kv.Value;
                        if (actorOwnedContextIds == null) continue;

                        foreach (var contextId in actorOwnedContextIds)
                        {
                            if (contextId != 0) ownedContextIds.Add(contextId);
                        }
                    }

                    EndOwnedPassiveContexts(ownedContextIds, frame);
                }
                finally
                {
                    s_ownerKeySetPool.Release(ownedContextIds);
                }

                foreach (var kv in _ownerKeysByActor)
                {
                    if (kv.Value != null) s_ownerKeySetPool.Release(kv.Value);
                }

                _ownerKeysByActor.Clear();
            }

            _passiveByOwnerKey.Clear();
        }

        public bool IsPassiveOwnerKey(long ownerKey)
        {
            return ownerKey != 0 && _passiveByOwnerKey.ContainsKey(ownerKey);
        }

        public string Name => "passive";

        public void CopyActiveOwnerKeys(List<long> destination)
        {
            if (destination == null) return;
            destination.Clear();
            foreach (var ownerKey in _passiveByOwnerKey.Keys)
            {
                if (ownerKey != 0) destination.Add(ownerKey);
            }
        }

        public bool IsMatch(long ownerKey, int triggerId)
        {
            return TryGetPassiveBinding(ownerKey, triggerId, out _);
        }

        public bool CanExecute(long ownerKey, int triggerId)
        {
            if (!TryGetPassiveBinding(ownerKey, triggerId, out var binding)) return true;

            var cooldownMs = binding.PassiveSkill.CooldownMs;
            if (cooldownMs <= 0) return true;

            var now = GetCurrentTimeMs();
            return binding.Runtime.CooldownEndTimeMs <= 0L || now >= binding.Runtime.CooldownEndTimeMs;
        }

        public void Complete(long ownerKey, int triggerId)
        {
            if (!TryGetPassiveBinding(ownerKey, triggerId, out var binding)) return;

            var cooldownMs = binding.PassiveSkill.CooldownMs;
            if (cooldownMs <= 0) return;

            binding.Runtime.CooldownDurationMs = cooldownMs;
            binding.Runtime.CooldownEndTimeMs = GetCurrentTimeMs() + cooldownMs;
        }

        public bool TryGetExecutionSource(long ownerKey, int triggerId, out MobaOwnerBoundTriggerExecutionSource source)
        {
            source = default;
            if (!TryGetPassiveBinding(ownerKey, triggerId, out var binding)) return false;
            if (binding.ActorId <= 0 || ownerKey == 0) return false;

            source = new MobaOwnerBoundTriggerExecutionSource(
                binding.ActorId,
                binding.ActorId,
                ownerKey,
                ownerKey,
                ownerKey,
                binding.PassiveSkillId);
            return source.HasExecutionSource;
        }

        public bool CanExecuteOwnerBoundTrigger(long ownerKey, int triggerId)
        {
            return CanExecute(ownerKey, triggerId);
        }

        public void CompleteOwnerBoundTrigger(long ownerKey, int triggerId)
        {
            Complete(ownerKey, triggerId);
        }

        public void Dispose()
        {
            ReleaseAllOwnedPassiveContexts();
        }

        private void SyncListeners(global::ActorEntity entity, List<PassiveSkillTriggerListenerRuntime> listeners, int frame)
        {
            var passiveSkills = entity.skillLoadout.PassiveSkills;
            if (passiveSkills == null) passiveSkills = Array.Empty<PassiveSkillRuntime>();

            var desired = BuildDesiredPassiveSkillIdSet(passiveSkills);
            try
            {
                RemoveObsoleteListeners(listeners, desired, frame);

                for (int i = 0; i < passiveSkills.Length; i++)
                {
                    var runtime = passiveSkills[i];
                    if (runtime == null) continue;

                    var passiveSkillId = runtime.PassiveSkillId;
                    if (passiveSkillId <= 0) continue;

                    if (!_configs.TryGetPassiveSkill(passiveSkillId, out var passiveSkill) || passiveSkill == null)
                    {
                        Log.Warning($"[MobaPassiveSkillLifecycleService] Passive skill config not found. actor={entity.actorId.Value} passiveSkillId={passiveSkillId} frame={frame}");
                        continue;
                    }

                    if (ContainsListener(listeners, passiveSkillId)) continue;

                    var listener = new PassiveSkillTriggerListenerRuntime
                    {
                        PassiveSkillId = passiveSkillId,
                    };

                    EnsurePassiveSkillContext(entity, passiveSkillId, listener, frame);
                    if (listener.SourceContextId == 0)
                    {
                        Log.Warning($"[MobaPassiveSkillLifecycleService] Passive skill listener registered without source context. actor={entity.actorId.Value} passiveSkillId={passiveSkillId} frame={frame}");
                    }

                    listeners.Add(listener);
                }
            }
            finally
            {
                s_passiveSkillIdSetPool.Release(desired);
            }
        }

        private HashSet<int> BuildDesiredPassiveSkillIdSet(PassiveSkillRuntime[] passiveSkills)
        {
            var desired = s_passiveSkillIdSetPool.Get();
            if (passiveSkills == null || passiveSkills.Length == 0) return desired;

            for (int i = 0; i < passiveSkills.Length; i++)
            {
                var runtime = passiveSkills[i];
                if (runtime == null) continue;

                var passiveSkillId = runtime.PassiveSkillId;
                if (passiveSkillId <= 0) continue;
                if (!_configs.TryGetPassiveSkill(passiveSkillId, out var passiveSkill) || passiveSkill == null) continue;

                desired.Add(passiveSkillId);
            }

            return desired;
        }

        private void RemoveObsoleteListeners(List<PassiveSkillTriggerListenerRuntime> listeners, HashSet<int> desired, int frame)
        {
            if (listeners == null || listeners.Count == 0) return;

            var ownedContextIds = s_ownerKeySetPool.Get();
            try
            {
                for (int i = listeners.Count - 1; i >= 0; i--)
                {
                    var listener = listeners[i];
                    if (listener == null) continue;
                    if (desired != null && desired.Contains(listener.PassiveSkillId)) continue;

                    if (listener.SourceContextId != 0) ownedContextIds.Add(listener.SourceContextId);
                    listeners.RemoveAt(i);
                }

                EndOwnedPassiveContexts(ownedContextIds, frame);
            }
            finally
            {
                s_ownerKeySetPool.Release(ownedContextIds);
            }
        }

        private void RemoveAllListeners(global::ActorEntity entity, int frame)
        {
            if (entity == null || !entity.hasPassiveSkillTriggerListeners) return;

            var listeners = entity.passiveSkillTriggerListeners.Active;
            if (listeners == null || listeners.Count == 0) return;

            var ownedContextIds = s_ownerKeySetPool.Get();
            try
            {
                for (int i = listeners.Count - 1; i >= 0; i--)
                {
                    var listener = listeners[i];
                    if (listener == null) continue;
                    if (listener.SourceContextId != 0) ownedContextIds.Add(listener.SourceContextId);
                    listeners.RemoveAt(i);
                }

                EndOwnedPassiveContexts(ownedContextIds, frame);
            }
            finally
            {
                s_ownerKeySetPool.Release(ownedContextIds);
            }
        }

        private void EndOwnedPassiveContexts(IEnumerable<long> ownedContextIds, int frame)
        {
            if (ownedContextIds == null) return;

            foreach (var ownedContextId in ownedContextIds)
            {
                if (ownedContextId == 0) continue;

                // This context is a passive root created by EnsurePassiveSkillContext.
                // Its numeric value is also used as an owner routing key, but owner keys alone
                // never grant permission to end an execution context.
                try
                {
                    _continuousProcesses?.EndOwnerProcesses(ownedContextId, AbilityKit.Continuous.ContinuousEndReason.CleanedUp);
                    _passiveByOwnerKey.Remove(ownedContextId);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[MobaPassiveSkillLifecycleService] Owner runtime cleanup failed. ownerKey={ownedContextId}");
                }

                try
                {
                    _executionContexts.End(ownedContextId, (int)MobaExecutionEndReason.Cancelled, frame);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[MobaPassiveSkillLifecycleService] ExecutionContexts.End failed. ownedContextId={ownedContextId} frame={frame}");
                }

                try
                {
                    _ownerBlackboards?.Release(ownedContextId);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[MobaPassiveSkillLifecycleService] Owner Blackboard release failed. ownerKey={ownedContextId}");
                }
            }
        }

        private void EnsurePassiveSkillContext(global::ActorEntity entity, int passiveSkillId, PassiveSkillTriggerListenerRuntime listener, int frame)
        {
            if (entity == null || listener == null) return;
            if (listener.SourceContextId != 0) return;
            if (!entity.hasActorId) return;

            try
            {
                var actorId = entity.actorId.Value;
                listener.SourceContextId = _executionContexts.Create(new MobaExecutionContextCreateRequest(
                    MobaExecutionKind.PassiveActivation,
                    passiveSkillId,
                    actorId,
                    actorId,
                    frame: frame)).ContextId;
                _ownerBlackboards?.Acquire(listener.SourceContextId);
            }
            catch (Exception ex)
            {
                Log.Exception(ex, $"[MobaPassiveSkillLifecycleService] ExecutionContexts.Create failed. actor={entity.actorId.Value} passiveSkillId={passiveSkillId} frame={frame}");
                listener.SourceContextId = 0;
            }
        }

        private void SyncOngoingTriggerPlans(global::ActorEntity entity, List<PassiveSkillTriggerListenerRuntime> listeners, int frame,
            bool preserveIntervals)
        {
            if (entity == null) return;
            if (!entity.hasActorId || !entity.hasSkillLoadout) return;

            var actorId = entity.actorId.Value;
            var desiredOwnerKeys = s_ownerKeySetPool.Get();
            var ownerKeyByPassiveSkillId = s_ownerKeyByPassiveSkillIdPool.Get();

            try
            {
                if (listeners != null)
                {
                    for (int i = 0; i < listeners.Count; i++)
                    {
                        var listener = listeners[i];
                        if (listener == null) continue;
                        if (listener.PassiveSkillId <= 0) continue;
                        if (listener.SourceContextId == 0) continue;

                        if (!ownerKeyByPassiveSkillId.ContainsKey(listener.PassiveSkillId))
                        {
                            ownerKeyByPassiveSkillId[listener.PassiveSkillId] = listener.SourceContextId;
                            desiredOwnerKeys.Add(listener.SourceContextId);
                        }
                    }
                }

                RemoveStaleOwnerRuntimeState(entity, actorId, desiredOwnerKeys);
                SyncPassiveOwnerBindings(entity, ownerKeyByPassiveSkillId);
                ApplyDesiredOngoingTriggerPlans(entity, ownerKeyByPassiveSkillId);
                if (!preserveIntervals)
                    SyncPassiveTriggerIntervalContinuouses(entity, ownerKeyByPassiveSkillId, frame);
                StorePreviousOwnerKeys(actorId, desiredOwnerKeys);
            }
            finally
            {
                s_ownerKeyByPassiveSkillIdPool.Release(ownerKeyByPassiveSkillId);
                s_ownerKeySetPool.Release(desiredOwnerKeys);
            }
        }

        private void RemoveStaleOwnerRuntimeState(global::ActorEntity entity, int actorId, HashSet<long> desiredOwnerKeys)
        {
            var previous = GetPreviousOwnerKeys(actorId);
            if (previous == null || previous.Count == 0) return;

            foreach (var ownerKey in previous)
            {
                if (desiredOwnerKeys != null && desiredOwnerKeys.Contains(ownerKey)) continue;

                _continuousProcesses?.EndOwnerProcesses(ownerKey, AbilityKit.Continuous.ContinuousEndReason.CleanedUp);
                _passiveByOwnerKey.Remove(ownerKey);
            }
        }

        private void SyncPassiveOwnerBindings(global::ActorEntity entity, Dictionary<int, long> ownerKeyByPassiveSkillId)
        {
            if (entity == null || !entity.hasSkillLoadout || ownerKeyByPassiveSkillId == null) return;
            if (!entity.hasActorId) return;

            var actorId = entity.actorId.Value;
            var passiveSkills = entity.skillLoadout.PassiveSkills;
            if (passiveSkills == null || passiveSkills.Length == 0) return;

            foreach (var kv in ownerKeyByPassiveSkillId)
            {
                var passiveSkillId = kv.Key;
                var ownerKey = kv.Value;
                if (passiveSkillId <= 0 || ownerKey == 0) continue;
                if (!_configs.TryGetPassiveSkill(passiveSkillId, out var passiveSkill) || passiveSkill == null) continue;
                if (!TryGetPassiveRuntime(passiveSkills, passiveSkillId, out var runtime) || runtime == null) continue;

                _passiveByOwnerKey[ownerKey] = new PassiveOwnerBinding(actorId, passiveSkillId, runtime, passiveSkill);
            }
        }

        private static bool TryGetPassiveRuntime(PassiveSkillRuntime[] passiveSkills, int passiveSkillId, out PassiveSkillRuntime runtime)
        {
            runtime = null;
            if (passiveSkills == null || passiveSkillId <= 0) return false;

            for (int i = 0; i < passiveSkills.Length; i++)
            {
                var candidate = passiveSkills[i];
                if (candidate == null || candidate.PassiveSkillId != passiveSkillId) continue;

                runtime = candidate;
                return true;
            }

            return false;
        }

        private void SyncPassiveTriggerIntervalContinuouses(global::ActorEntity entity, Dictionary<int, long> ownerKeyByPassiveSkillId, int frame)
        {
            if (_continuousProcesses == null) return;
            if (entity == null || !entity.hasActorId || ownerKeyByPassiveSkillId == null || ownerKeyByPassiveSkillId.Count == 0) return;

            var actorId = entity.actorId.Value;
            foreach (var kv in ownerKeyByPassiveSkillId)
            {
                var passiveSkillId = kv.Key;
                var ownerKey = kv.Value;
                if (passiveSkillId <= 0 || ownerKey == 0) continue;
                if (!_configs.TryGetPassiveSkill(passiveSkillId, out var passiveSkill) || passiveSkill == null) continue;

                var processIds = passiveSkill.ContinuousProcessIds;
                _continuousProcesses.EndMissingOwnerProcesses(ownerKey, processIds, AbilityKit.Continuous.ContinuousEndReason.CleanedUp);
                if (processIds == null || processIds.Count == 0)
                {
                    _continuousProcesses.ReconcileOwner(ownerKey);
                    continue;
                }

                for (int i = 0; i < processIds.Count; i++)
                {
                    var processId = processIds[i];
                    if (processId <= 0) continue;

                    var source = new MobaContextSourceView(
                        MobaContextSourceResolveKind.DirectProvider,
                        MobaContextSourceBoundary.LiveRuntime,
                        EffectContextKind.ContinuousPeriodic,
                        MobaExecutionKind.EffectExecution,
                        actorId,
                        actorId,
                        ownerKey,
                        ownerKey,
                        ownerKey,
                        ownerKey,
                        processId,
                        0,
                        frame,
                        "TriggerIntervalContinuous",
                        processId,
                        true,
                        default);
                    _continuousProcesses.UpsertProcess(processId, actorId, actorId, ownerKey, in source);
                }

                _continuousProcesses.ReconcileOwner(ownerKey);
            }
        }

        private void ApplyDesiredOngoingTriggerPlans(global::ActorEntity entity, Dictionary<int, long> ownerKeyByPassiveSkillId)
        {
            if (entity == null) return;

            var active = entity.hasOngoingTriggerPlans
                ? entity.ongoingTriggerPlans.Active
                : null;
            var changed = false;

            if (active != null)
            {
                for (int i = active.Count - 1; i >= 0; i--)
                {
                    var entry = active[i];
                    if (entry != null && ContainsOwnerKey(ownerKeyByPassiveSkillId, entry.OwnerKey)) continue;

                    active.RemoveAt(i);
                    changed = true;
                }
            }

            if (ownerKeyByPassiveSkillId != null)
            {
                foreach (var kv in ownerKeyByPassiveSkillId)
                {
                    var passiveSkillId = kv.Key;
                    var ownerKey = kv.Value;
                    if (ownerKey == 0) continue;
                    if (!_configs.TryGetPassiveSkill(passiveSkillId, out var passiveSkill) || passiveSkill == null) continue;

                    var triggerIds = passiveSkill.TriggerIds;
                    if (triggerIds == null || triggerIds.Count == 0)
                    {
                        changed |= RemoveOngoingTriggerPlan(active, ownerKey);
                        continue;
                    }

                    var entry = FindOngoingTriggerPlan(active, ownerKey);
                    if (entry == null)
                    {
                        if (active == null) active = new List<OngoingTriggerPlanEntry>(ownerKeyByPassiveSkillId.Count);
                        active.Add(new OngoingTriggerPlanEntry
                        {
                            OwnerKey = ownerKey,
                            TriggerIds = CopyTriggerIds(triggerIds),
                        });
                        changed = true;
                        continue;
                    }

                    if (AreTriggerIdsEqual(entry.TriggerIds, triggerIds)) continue;

                    entry.TriggerIds = CopyTriggerIds(triggerIds);
                    changed = true;
                }
            }

            if (!changed) return;

            if (active == null || active.Count == 0)
            {
                if (entity.hasOngoingTriggerPlans) entity.RemoveOngoingTriggerPlans();
                return;
            }

            var revision = entity.hasOngoingTriggerPlans ? entity.ongoingTriggerPlans.Revision + 1 : 1;
            if (entity.hasOngoingTriggerPlans) entity.ReplaceOngoingTriggerPlans(active, revision);
            else entity.AddOngoingTriggerPlans(active, revision);
        }

        private List<PassiveSkillTriggerListenerRuntime> EnsureListenerContainer(global::ActorEntity entity)
        {
            if (entity == null) return null;

            if (!entity.hasPassiveSkillTriggerListeners)
            {
                entity.AddPassiveSkillTriggerListeners(new List<PassiveSkillTriggerListenerRuntime>(4));
            }

            var listeners = entity.passiveSkillTriggerListeners.Active;
            if (listeners == null)
            {
                listeners = new List<PassiveSkillTriggerListenerRuntime>(4);
                entity.passiveSkillTriggerListeners.Active = listeners;
            }

            return listeners;
        }

        private static bool ContainsListener(List<PassiveSkillTriggerListenerRuntime> list, int passiveSkillId)
        {
            if (list == null || list.Count == 0) return false;

            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item == null) continue;
                if (item.PassiveSkillId == passiveSkillId) return true;
            }

            return false;
        }

        private static bool ContainsOwnerKey(Dictionary<int, long> ownerKeyByPassiveSkillId, long ownerKey)
        {
            if (ownerKeyByPassiveSkillId == null || ownerKey == 0) return false;

            foreach (var candidate in ownerKeyByPassiveSkillId.Values)
            {
                if (candidate == ownerKey) return true;
            }

            return false;
        }

        private static OngoingTriggerPlanEntry FindOngoingTriggerPlan(List<OngoingTriggerPlanEntry> active, long ownerKey)
        {
            if (active == null || ownerKey == 0) return null;

            for (int i = 0; i < active.Count; i++)
            {
                var entry = active[i];
                if (entry != null && entry.OwnerKey == ownerKey) return entry;
            }

            return null;
        }

        private static bool RemoveOngoingTriggerPlan(List<OngoingTriggerPlanEntry> active, long ownerKey)
        {
            if (active == null || ownerKey == 0) return false;

            for (int i = active.Count - 1; i >= 0; i--)
            {
                var entry = active[i];
                if (entry == null || entry.OwnerKey != ownerKey) continue;

                active.RemoveAt(i);
                return true;
            }

            return false;
        }

        private static bool AreTriggerIdsEqual(int[] current, IReadOnlyList<int> desired)
        {
            var currentLength = current?.Length ?? 0;
            var desiredCount = desired?.Count ?? 0;
            if (currentLength != desiredCount) return false;

            for (int i = 0; i < currentLength; i++)
            {
                if (current[i] != desired[i]) return false;
            }

            return true;
        }

        private static int[] CopyTriggerIds(IReadOnlyList<int> triggerIds)
        {
            var count = triggerIds?.Count ?? 0;
            if (count == 0) return Array.Empty<int>();

            var copy = new int[count];
            for (int i = 0; i < count; i++) copy[i] = triggerIds[i];
            return copy;
        }

        private void RemoveOngoingTriggerPlansByOwnerKeys(global::ActorEntity entity, IEnumerable<long> ownerKeys)
        {
            if (entity == null) return;
            if (ownerKeys == null) return;
            if (!entity.hasOngoingTriggerPlans) return;

            var oldList = entity.ongoingTriggerPlans.Active;
            if (oldList == null || oldList.Count == 0) return;

            var toRemove = s_ownerKeySetPool.Get();
            try
            {
                foreach (var ownerKey in ownerKeys)
                {
                    if (ownerKey != 0) toRemove.Add(ownerKey);
                }

                if (toRemove.Count == 0) return;

                var removedAny = false;

                for (int i = oldList.Count - 1; i >= 0; i--)
                {
                    var item = oldList[i];
                    if (item == null || !toRemove.Contains(item.OwnerKey)) continue;

                    oldList.RemoveAt(i);
                    removedAny = true;
                }

                if (!removedAny) return;

                foreach (var ownerKey in toRemove)
                {
                    _continuousProcesses?.EndOwnerProcesses(ownerKey, AbilityKit.Continuous.ContinuousEndReason.CleanedUp);
                    _passiveByOwnerKey.Remove(ownerKey);
                }

                var revision = entity.ongoingTriggerPlans.Revision + 1;
                if (oldList.Count == 0) entity.RemoveOngoingTriggerPlans();
                else entity.ReplaceOngoingTriggerPlans(oldList, revision);
            }
            finally
            {
                s_ownerKeySetPool.Release(toRemove);
            }
        }

        private HashSet<long> GetPreviousOwnerKeys(int actorId)
        {
            if (actorId <= 0) return null;
            return _ownerKeysByActor.TryGetValue(actorId, out var set) ? set : null;
        }

        private void StorePreviousOwnerKeys(int actorId, HashSet<long> desired)
        {
            if (actorId <= 0) return;

            if (_ownerKeysByActor.TryGetValue(actorId, out var oldSet))
            {
                _ownerKeysByActor.Remove(actorId);
                s_ownerKeySetPool.Release(oldSet);
            }

            var stored = s_ownerKeySetPool.Get();
            if (desired != null)
            {
                foreach (var ownerKey in desired)
                {
                    if (ownerKey != 0) stored.Add(ownerKey);
                }
            }

            _ownerKeysByActor[actorId] = stored;
        }

        private void ForgetPreviousOwnerKeys(int actorId)
        {
            if (actorId <= 0) return;
            if (!_ownerKeysByActor.TryGetValue(actorId, out var set)) return;

            foreach (var ownerKey in set)
            {
                _continuousProcesses?.EndOwnerProcesses(ownerKey, AbilityKit.Continuous.ContinuousEndReason.CleanedUp);
                _passiveByOwnerKey.Remove(ownerKey);
            }

            _ownerKeysByActor.Remove(actorId);
            s_ownerKeySetPool.Release(set);
        }

        private long GetCurrentTimeMs()
        {
            return MobaSkillRuntimeAccess.GetCurrentTimeMs(_frameTime);
        }

        private bool TryGetPassiveBinding(long ownerKey, int triggerId, out PassiveOwnerBinding binding)
        {
            binding = null;
            if (ownerKey == 0 || triggerId <= 0) return false;
            if (!_passiveByOwnerKey.TryGetValue(ownerKey, out binding) || binding == null) return false;
            if (binding.PassiveSkill == null || binding.Runtime == null) return false;
            return ContainsTriggerId(binding.PassiveSkill.TriggerIds, triggerId);
        }

        private static bool ContainsTriggerId(IReadOnlyList<int> triggerIds, int triggerId)
        {
            if (triggerIds == null || triggerIds.Count == 0) return false;
            for (int i = 0; i < triggerIds.Count; i++)
            {
                if (triggerIds[i] == triggerId) return true;
            }

            return false;
        }

        private sealed class PassiveOwnerBinding
        {
            public readonly int ActorId;
            public readonly int PassiveSkillId;
            public readonly PassiveSkillRuntime Runtime;
            public readonly PassiveSkillMO PassiveSkill;

            public PassiveOwnerBinding(int actorId, int passiveSkillId, PassiveSkillRuntime runtime, PassiveSkillMO passiveSkill)
            {
                ActorId = actorId;
                PassiveSkillId = passiveSkillId;
                Runtime = runtime;
                PassiveSkill = passiveSkill;
            }
        }
    }
}


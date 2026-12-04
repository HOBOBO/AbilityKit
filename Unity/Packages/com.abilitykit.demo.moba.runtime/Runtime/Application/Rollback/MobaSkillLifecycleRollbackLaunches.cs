using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Combat.Projectile;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Projectile.Launch;
using AbilityKit.Demo.Moba.Services.EntityConstruction;

namespace AbilityKit.Demo.Moba.Rollback
{
    /// <summary>
    /// 校验目标 Launcher 的跨 Provider 关系，并准备其拥有的发射运行时静默恢复。
    /// </summary>
    public sealed partial class MobaSkillLifecycleRollbackPreparation
    {
        /*
         * 只重建由目标 Launcher 与技能 retain 共同拥有的发射 Continuous。
         * Launcher 清理当帧遗留的 Continuous 仍沿用原地恢复合同，缺失时不得独立重建。
         */
        private List<IContinuous> PrepareProjectileLaunches(FrameIndex frame, MobaSkillLifecycleSnapshotIndex target,
            MobaContinuousLocalCheckpoint[] order, int[] actorIds, bool allowRetractedLaunchers)
        {
            var actors = new HashSet<int>(actorIds);
            var nodes = target.Contexts;
            var live = new Dictionary<(string, long, string, int), MobaProjectileLaunchContinuous>();
            foreach (var instance in _continuous.GetAllContinuous())
                if (instance is MobaProjectileLaunchContinuous launch)
                    live.Add(MobaContinuousLocalCheckpoint.Capture(launch).Key, launch);
            var result = new List<IContinuous>();
            var launchers = new HashSet<int>();
            foreach (var entry in order)
            {
                if (entry == null || entry.Type != typeof(MobaProjectileLaunchContinuous).FullName) continue;
                var state = entry.ProjectileLaunch;
                if (state == null || state.StartFrame > frame.Value || !launchers.Add(state.LauncherActorId) ||
                    !actors.Contains(state.CasterActorId) || !actors.Contains(state.SourceActorId))
                    throw new InvalidOperationException("Invalid projectile launch Continuous checkpoint identity.");
                if (live.TryGetValue(entry.Key, out var existing))
                {
                    var current = MobaProjectileLaunchContinuousRollbackState.Capture(existing);
                    if (!MobaSkillLifecycleCheckpointCodec.Encode(current).AsSpan().SequenceEqual(
                        MobaSkillLifecycleCheckpointCodec.Encode(state)))
                        throw new InvalidOperationException("Surviving launch Continuous changed its immutable request or result identity.");
                    result.Add(existing);
                }
                else if (!actors.Contains(state.LauncherActorId))
                    throw new InvalidOperationException("Local Continuous membership is outside declared recovery ownership.");
                else
                {
                    var restored = _projectileService?.PrepareRollbackLaunch(state) ??
                        throw new InvalidOperationException("Launcher recovery requires the world projectile service.");
                    var source = restored.Request.SourceContext;
                    source.TryGetOrigin(out var origin);
                    var handle = source.SkillRuntimeHandle;
                    var parent = target.RequireRuntime(in handle);
                    var retain = target.RequireOwnedChild(in handle, MobaSkillRuntimeChildKind.ProjectileLauncher,
                        state.LauncherActorId);
                    var node = target.RequireSource(MobaExecutionKind.ProjectileLaunch, state.CasterActorId,
                        state.ProjectileId, retain.ChildContextId, source.RootContextId);
                    if (retain.ChildConfigId != state.LauncherId || parent.CasterActorId != state.CasterActorId ||
                        node.TargetActorId != source.InitialTargetActorId ||
                        node.ParentContextId != origin.EffectiveParentContextId || node.RootContextId != source.RootContextId ||
                        node.OwnerContextId != source.OwnerContextId || node.CreatedFrame != state.StartFrame ||
                        state.SourceActorId != state.CasterActorId ||
                        !origin.SkillRuntimeHandle.Equals(source.SkillRuntimeHandle) ||
                        source.RootContextId != source.SkillRuntimeHandle.RootContextId ||
                        origin.EffectiveRootContextId != source.RootContextId || origin.OwnerContextId != source.OwnerContextId ||
                        !nodes.ContainsKey(source.SourceContextId) || !nodes.ContainsKey(origin.EffectiveParentContextId) ||
                        source.InitialTargetActorId > 0 && !actors.Contains(source.InitialTargetActorId) ||
                        entry.State != (int)ContinuousState.Active && entry.State != (int)ContinuousState.Paused)
                        throw new InvalidOperationException("Projectile launch Continuous has no exact target Launcher retain.");
                    if (MobaContinuousLocalCheckpoint.Capture(restored).Key != entry.Key)
                        throw new InvalidOperationException("Projectile launch Continuous identity differs from its request.");
                    result.Add(restored);
                }
                live.Remove(entry.Key);
            }
            /*
             * 仅撤下出生晚于目标且归属已证明的 Launcher 控制器；其它实例继续严格校验。
             */
            foreach (var launch in live.Values)
            {
                var state = MobaProjectileLaunchContinuousRollbackState.Capture(launch);
                if (!actors.Contains(state.LauncherActorId))
                    ValidatePredictedLaunchRetraction(frame, target, state, allowRetractedLaunchers);
                else result.Add(launch);
            }
            return result;
        }

        /// <summary>
        /// 目标之外的 Launcher 复用 Actor 出生证明与现有完整 Launcher 关系校验。
        /// 当前载荷只在本次预检使用，不作为另一套按帧历史或跨 Provider 放行缓存。
        /// </summary>
        private HashSet<int> ValidateExtraLaunchers(RollbackSnapshotPreflightContext context,
            MobaSkillLifecycleSnapshotIndex target, MobaActorRollbackCommandRuntime commands)
        {
            var extras = new HashSet<int>();
            foreach (var pair in _actors.Entries)
                if (!target.ActorIds.Contains(pair.Key) && pair.Value.hasProjectileLauncher) extras.Add(pair.Key);
            if (extras.Count == 0) return extras;
            if (_projectileService == null || _projectileLinks == null || _projectiles == null)
                throw new InvalidOperationException("Extra Launcher requires its original projectile owners.");
            var births = commands.ValidateLiveActorBirths(context.Frame, extras, MobaEntityKind.ProjectileLauncher,
                context.RequirePayload(commands.StateProvider.Key).ToArray());
            var frame = _frameTime.Frame;
            var entries = new List<WorldRollbackSnapshotEntry>();
            foreach (var key in new[] { MobaEntitasEntityRollbackProvider.DefaultKey,
                MobaEntitasComponentRollbackProvider.DefaultKey, ProjectileRollbackProvider.DefaultKey,
                MobaProjectileLinkRollbackProvider.DefaultKey, FrameTimeRollbackStateProvider.DefaultKey })
            {
                if (!context.Providers.TryGetValue(key, out var provider))
                    throw new InvalidOperationException("Extra Launcher requires its original state providers.");
                entries.Add(new WorldRollbackSnapshotEntry(key, provider.Export(frame)));
            }
            var currentPayload = Capture(frame);
            entries.Add(new WorldRollbackSnapshotEntry(MobaSkillLifecycleRollbackProvider.DefaultKey, currentPayload));
            var currentContext = new RollbackSnapshotPreflightContext(frame, entries, context.Providers);
            var current = MobaSkillLifecycleSnapshotIndex.Read(frame, currentPayload);
            var components = MobaEntitasComponentRollbackProvider.ReadSnapshotSummaries(
                currentContext.RequirePayload(MobaEntitasComponentRollbackProvider.DefaultKey).ToArray(), frame.Value);
            var launcherIds = new HashSet<int>();
            foreach (var component in components)
                if (component.HasProjectileLauncher) launcherIds.Add(component.ActorId);
            ValidateLauncherSnapshot(currentContext, current, components, launcherIds);
            ((MobaProjectileLinkRollbackProvider)context.Providers[MobaProjectileLinkRollbackProvider.DefaultKey])
                .ValidateSnapshot(currentContext);

            var targetPhysics = context.RequirePayload(ProjectileRollbackProvider.DefaultKey).ToArray();
            foreach (var projectile in ProjectileRollbackProvider.ReadProjectileSnapshot(targetPhysics, context.Frame).Items)
                if (extras.Contains(projectile.LauncherActorId))
                    throw new InvalidOperationException("Target projectile still depends on an extra Launcher.");
            foreach (var schedule in ProjectileRollbackProvider.ReadScheduleSnapshot(targetPhysics, context.Frame))
                if (extras.Contains(schedule.LauncherActorId))
                    throw new InvalidOperationException("Target schedule still depends on an extra Launcher.");
            foreach (var link in MobaProjectileLinkRollbackProvider.ReadLauncherSnapshot(
                context.RequirePayload(MobaProjectileLinkRollbackProvider.DefaultKey).ToArray()))
                if (extras.Contains(link.ActorId))
                    throw new InvalidOperationException("Target source link still owns an extra Launcher.");
            foreach (var retain in target.Retains)
                if (retain.ChildKind == (int)MobaSkillRuntimeChildKind.ProjectileLauncher && extras.Contains((int)retain.ChildId))
                    throw new InvalidOperationException("Target retain still owns an extra Launcher.");
            foreach (var id in extras)
            {
                _actors.TryGet(id, out var actor);
                var component = actor.projectileLauncher;
                _projectileService.ValidateRollbackLauncher(component.LauncherId, component.ProjectileId);
                if (actor.isFlyingProjectileTag || actor.hasSummonMeta || actor.hasActorDespawnRequest ||
                    !_projectileLinks.TryGetLauncherSource(id, out var source) ||
                    !current.Contexts.TryGetValue(source.SourceContextId, out var node) ||
                    node.CreatedFrame > births[id].Frame.Value || births[id].Frame.Value > frame.Value)
                    throw new InvalidOperationException("Extra Launcher has invalid birth or source relationships.");
                ValidateRetractionSource(context.Frame, target, node);
            }
            var physical = ProjectileRollbackProvider.ReadProjectileSnapshot(
                currentContext.RequirePayload(ProjectileRollbackProvider.DefaultKey).ToArray(), frame);
            foreach (var projectile in physical.Items)
                if (extras.Contains(projectile.LauncherActorId) &&
                    (!_projectileLinks.TryGetActorId(new ProjectileId(projectile.Id), out var actorId) ||
                     target.ActorIds.Contains(actorId)))
                    throw new InvalidOperationException("Extra Launcher child has no retractable projectile actor.");
            return extras;
        }

        /// <summary>
        /// 结构阶段已撤 Actor 后仍重新验证控制器的冻结身份和领域所有权，随后静默替换注册名单。
        /// 完整快照预检在结构阶段前另行验证 Actor journal，单份入口不能撤下未证明的存活 Actor。
        /// </summary>
        private void ValidatePredictedLaunchRetraction(FrameIndex frame, MobaSkillLifecycleSnapshotIndex target,
            MobaProjectileLaunchContinuousRollbackState state, bool allowRetractedLaunchers)
        {
            if ((!allowRetractedLaunchers && !_actors.Contains(state.LauncherActorId)) ||
                state.StartFrame <= frame.Value || _projectileService == null || _projectileLinks == null ||
                !_projectileLinks.TryGetLauncherSource(state.LauncherActorId, out var source) ||
                !_skills.ExecutionContextRegistry.TryGet(source.SourceContextId, out var node) || node.IsEnded ||
                node.CreatedFrame != state.StartFrame || node.Kind != MobaExecutionKind.ProjectileLaunch ||
                node.ConfigId != state.ProjectileId || node.SourceActorId != state.CasterActorId ||
                node.RootContextId != source.RootContextId || node.OwnerContextId != source.OwnerContextId ||
                !_projectileLinks.TryGetLauncherRetain(state.LauncherActorId, out var retain) ||
                !retain.Runtime.Equals(source.SkillRuntimeHandle) ||
                retain.Child.Kind != MobaSkillRuntimeChildKind.ProjectileLauncher ||
                retain.Child.ChildId != state.LauncherActorId || retain.Child.ContextId != source.SourceContextId ||
                retain.Child.ConfigId != state.LauncherId ||
                !_skills.TryFindRetain(retain.Runtime, retain.Child, out var actual) || !actual.Equals(retain))
                throw new InvalidOperationException("Extra launch controller has no exact post-target Launcher ownership.");
            var detached = _projectileService.PrepareRollbackLaunch(state);
            var original = detached.Request.SourceContext;
            if (!original.SkillRuntimeHandle.Equals(source.SkillRuntimeHandle) ||
                original.RootContextId != source.RootContextId || original.OwnerContextId != source.OwnerContextId ||
                original.SourceActorId != source.SourceActorId || original.InitialTargetActorId != source.InitialTargetActorId)
                throw new InvalidOperationException("Extra launch controller changed its frozen source request.");
            ValidateRetractionSource(frame, target, node);
            if (_actors.Contains(state.LauncherActorId))
            {
                if (_entities == null || !_entities.TryGetActorRollbackCommands(out var commands))
                    throw new InvalidOperationException("Extra launch controller requires its Actor birth journal.");
                var births = commands.ValidateLiveActorBirths(frame, new HashSet<int> { state.LauncherActorId },
                    MobaEntityKind.ProjectileLauncher);
                if (births[state.LauncherActorId].Frame.Value != state.StartFrame)
                    throw new InvalidOperationException("Extra launch controller differs from its Actor birth frame.");
            }
        }

        private static void ValidateRetractionSource(FrameIndex frame, MobaSkillLifecycleSnapshotIndex target,
            MobaExecutionContextNode node)
        {
            if (target.Contexts.TryGetValue(node.ContextId, out var old))
            {
                if (node.CreatedFrame > frame.Value || !MobaExecutionContextRegistry.HasSameIdentity(node, old))
                    throw new InvalidOperationException("Extra Launcher changed a surviving source identity.");
            }
            else if (node.CreatedFrame <= frame.Value)
                throw new InvalidOperationException("Extra Launcher source is absent without post-target birth proof.");
        }

        private void ValidateLauncherSnapshot(RollbackSnapshotPreflightContext context,
            MobaSkillLifecycleSnapshotIndex lifecycle, MobaEntitasComponentSnapshotSummary[] components,
            HashSet<int> launcherIds)
        {
            var sections = lifecycle.Sections;
            var order = MobaSkillLifecycleCheckpointCodec.Decode<MobaContinuousLocalCheckpoint[]>(sections["continuous-local"]);
            if (launcherIds.Count == 0) return;
            var links = MobaProjectileLinkRollbackProvider.ReadLauncherSnapshot(
                context.RequirePayload(MobaProjectileLinkRollbackProvider.DefaultKey).ToArray());
            var byActor = MobaEntitasComponentRollbackProvider.IndexActorSummaries(components);
            var physicsPayload = context.RequirePayload(ProjectileRollbackProvider.DefaultKey).ToArray();
            var physics = ProjectileRollbackProvider.ReadProjectileSnapshot(physicsPayload, context.Frame);
            var projectileCounts = new Dictionary<int, int>();
            foreach (var projectile in physics.Items)
                if (launcherIds.Contains(projectile.LauncherActorId))
                {
                    projectileCounts.TryGetValue(projectile.LauncherActorId, out var count);
                    projectileCounts[projectile.LauncherActorId] = count + 1;
                    if (!byActor.TryGetValue(projectile.LauncherActorId, out var component) || !component.HasProjectileLauncher ||
                        component.LauncherProjectileId != projectile.TemplateId || component.LauncherRootActorId != projectile.RootActorId)
                        throw new InvalidOperationException("Physical projectile disagrees with its target Launcher.");
                }
            foreach (var component in components)
                if (component.HasProjectileLauncher)
                {
                    projectileCounts.TryGetValue(component.ActorId, out var count);
                    if (component.LauncherActiveBullets != count)
                        throw new InvalidOperationException("Launcher active bullet count disagrees with target physical projectiles.");
                }
            var launches = new Dictionary<int, MobaContinuousLocalCheckpoint>();
            foreach (var entry in order)
                if (entry?.Type == typeof(MobaProjectileLaunchContinuous).FullName)
                {
                    if (entry.ProjectileLaunch == null || !launches.TryAdd(entry.ProjectileLaunch.LauncherActorId, entry))
                        throw new InvalidOperationException("Launcher Continuous checkpoint is missing or duplicated.");
                }
            var linked = new HashSet<int>();
            long? stoppedNowMs = null;
            var scheduledLaunchers = new HashSet<int>();
            foreach (var schedule in ProjectileRollbackProvider.ReadScheduleSnapshot(physicsPayload, context.Frame))
                scheduledLaunchers.Add(schedule.LauncherActorId);
            foreach (var link in links)
            {
                if (!launcherIds.Contains(link.ActorId) || !linked.Add(link.ActorId))
                    throw new InvalidOperationException("Launcher link is outside the target component roster.");
                if (!launches.TryGetValue(link.ActorId, out var entry))
                {
                    /*
                     * 同次预检只读取一次目标时钟；不把派生值缓存到跨恢复调用的状态中。
                     */
                    if (!stoppedNowMs.HasValue)
                    {
                        var clock = new FrameTime();
                        new FrameTimeRollbackStateProvider(clock).Import(context.Frame,
                            context.RequirePayload(FrameTimeRollbackStateProvider.DefaultKey).ToArray());
                        if (clock.Frame.Value != context.Frame.Value || !MobaWorldClockRollbackProvider.IsValidTime(clock.Time))
                            throw new InvalidOperationException("Stopped Launcher requires a valid target frame clock.");
                        stoppedNowMs = (long)MathF.Round(clock.Time * 1000f);
                    }
                    ValidateStoppedLauncher(lifecycle, in link, byActor[link.ActorId], scheduledLaunchers, stoppedNowMs.Value);
                    continue;
                }
                var state = entry.ProjectileLaunch;
                /*
                 * 未关联技能 runtime 的存活对象仍只允许原地恢复，不获得重建资格。
                 */
                if (!link.Retain.IsValid && _actors.TryGet(link.ActorId, out _))
                {
                    var survives = false;
                    foreach (var instance in _continuous.GetAllContinuous())
                        if (instance is MobaProjectileLaunchContinuous current &&
                            MobaContinuousLocalCheckpoint.Capture(current).Key == entry.Key) survives = true;
                    if (survives) continue;
                }
                if (_projectileService == null)
                    throw new InvalidOperationException("Launcher recovery requires the world projectile service.");
                var detached = _projectileService.PrepareRollbackLaunch(state);
                var request = detached.Request;
                var original = request.SourceContext;
                original.TryGetOrigin(out var origin);
                var source = link.Source;
                var retain = link.Retain;
                if (!retain.IsValid || !retain.Runtime.Equals(original.SkillRuntimeHandle) ||
                    !source.SkillRuntimeHandle.Equals(original.SkillRuntimeHandle) ||
                    !origin.SkillRuntimeHandle.Equals(original.SkillRuntimeHandle) ||
                    original.RootContextId != original.SkillRuntimeHandle.RootContextId ||
                    source.RootContextId != original.RootContextId || source.OwnerContextId != original.OwnerContextId ||
                    source.SourceActorId != state.CasterActorId || state.SourceActorId != state.CasterActorId ||
                    source.InitialTargetActorId != original.InitialTargetActorId || source.ProjectileConfigId != state.ProjectileId ||
                    retain.Child.Kind != MobaSkillRuntimeChildKind.ProjectileLauncher ||
                    retain.Child.ChildId != link.ActorId || retain.Child.ConfigId != state.LauncherId ||
                    retain.Child.ContextId != source.SourceContextId ||
                    !lifecycle.Contexts.TryGetValue(source.SourceContextId, out var node) || node.IsEnded ||
                    node.Kind != MobaExecutionKind.ProjectileLaunch || node.ConfigId != state.ProjectileId ||
                    node.SourceActorId != state.CasterActorId || node.TargetActorId != original.InitialTargetActorId ||
                    node.ParentContextId != origin.EffectiveParentContextId || node.RootContextId != source.RootContextId ||
                    node.OwnerContextId != source.OwnerContextId || node.CreatedFrame != state.StartFrame ||
                    !lifecycle.Contexts.ContainsKey(original.SourceContextId) ||
                    !lifecycle.Contexts.ContainsKey(origin.EffectiveParentContextId) ||
                    origin.EffectiveRootContextId != original.RootContextId || origin.OwnerContextId != original.OwnerContextId)
                    throw new InvalidOperationException("Launcher source, request, parent runtime or retain relationships disagree.");
                lifecycle.RequireRetain(in retain);
                if (!byActor.TryGetValue(link.ActorId, out var component) || !component.HasProjectileLauncher)
                    throw new InvalidOperationException("Launcher has no target component snapshot.");
                if (component.LauncherId != state.LauncherId || component.LauncherProjectileId != state.ProjectileId ||
                    component.LauncherRootActorId != state.CasterActorId || component.ScheduleId != state.ScheduleId ||
                    component.LauncherIntervalFrames != state.IntervalFrames ||
                    component.LauncherTotalCount != state.TotalCount || component.LauncherEndTimeMs != state.EndTimeMs)
                    throw new InvalidOperationException("Launcher component and Continuous result fields disagree.");
            }
            if (!linked.SetEquals(launcherIds))
                throw new InvalidOperationException("Target Launcher component has no source link.");
            foreach (var launch in launches)
                if (lifecycle.ActorIds.Contains(launch.Key) && !linked.Contains(launch.Key))
                    throw new InvalidOperationException("Target launch Continuous has no Launcher relationship.");
        }

        /// <summary>
        /// 内置 Repeat 停止后，未来发射权已撤销，Launcher 与弹体仍按原领域规则存续。
        /// 用目标组件、完整任务集和来源所有权证明该状态；不保存历史完成记录或复活控制器。
        /// </summary>
        private void ValidateStoppedLauncher(MobaSkillLifecycleSnapshotIndex target,
            in MobaProjectileLauncherLinkRollbackEntry link, MobaEntitasComponentSnapshotSummary component,
            ISet<int> scheduledLaunchers, long nowMs)
        {
            if (_projectileService == null)
                throw new InvalidOperationException("Launcher recovery requires the world projectile service.");
            _projectileService.ValidateRollbackLauncher(component.LauncherId, component.LauncherProjectileId);
            if (component.ScheduleId != 0 || scheduledLaunchers.Contains(link.ActorId) ||
                component.LauncherEndTimeMs < 0 || component.LauncherEndTimeMs > nowMs ||
                component.LauncherTotalCount <= 0 || component.LauncherActiveBullets < 0)
                throw new InvalidOperationException("Launcher without a Continuous still has future or invalid launch work.");

            var source = link.Source;
            var retain = link.Retain;
            var handle = source.SkillRuntimeHandle;
            var parent = target.RequireRuntime(in handle);
            var node = target.RequireSource(MobaExecutionKind.ProjectileLaunch, source.SourceActorId,
                component.LauncherProjectileId, source.SourceContextId, source.RootContextId);
            target.RequireOwnedChild(in handle, MobaSkillRuntimeChildKind.ProjectileLauncher, link.ActorId,
                source.SourceContextId, component.LauncherId);
            target.RequireRetain(in retain);
            source.TryGetOrigin(out var origin);
            if (!retain.IsValid || !retain.Runtime.Equals(handle) ||
                retain.Child.Kind != MobaSkillRuntimeChildKind.ProjectileLauncher || retain.Child.ChildId != link.ActorId ||
                retain.Child.ContextId != source.SourceContextId || retain.Child.ConfigId != component.LauncherId ||
                parent.CasterActorId != source.SourceActorId || component.LauncherRootActorId != source.SourceActorId ||
                source.ProjectileConfigId != component.LauncherProjectileId || source.RootContextId != handle.RootContextId ||
                node.TargetActorId != source.InitialTargetActorId || node.RootContextId != source.RootContextId ||
                node.OwnerContextId != source.OwnerContextId || !target.Contexts.ContainsKey(node.ParentContextId) ||
                !target.Contexts.ContainsKey(source.OwnerContextId) || !target.ActorIds.Contains(source.SourceActorId) ||
                source.InitialTargetActorId > 0 && !target.ActorIds.Contains(source.InitialTargetActorId) ||
                !origin.SkillRuntimeHandle.Equals(handle) || origin.SourceActorId != source.SourceActorId ||
                origin.TargetActorId != source.InitialTargetActorId || origin.ImmediateKind != MobaExecutionKind.ProjectileLaunch ||
                origin.ImmediateConfigId != source.ProjectileConfigId || origin.ImmediateContextId != source.SourceContextId ||
                origin.EffectiveParentContextId != source.SourceContextId || origin.EffectiveRootContextId != source.RootContextId ||
                origin.OwnerContextId != source.OwnerContextId)
                throw new InvalidOperationException("Stopped Launcher source, parent runtime or retain relationships disagree.");
        }
    }
}

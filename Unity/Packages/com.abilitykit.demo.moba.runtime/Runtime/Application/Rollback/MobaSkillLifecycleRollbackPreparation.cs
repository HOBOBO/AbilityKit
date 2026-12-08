using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Services.Projectile;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Rollback
{
    /// <summary>
    /// 捕获并联合预检已批准范围内的技能生命周期状态。完整快照预检只读验证结构投影，
    /// Commit 在实际结构恢复后重新校验，并保留组内失败补偿。
    /// </summary>
    public sealed partial class MobaSkillLifecycleRollbackPreparation
    {
        private readonly Services.Motion.MobaLocomotionRuntimeService _locomotion;
        private readonly Services.Motion.MobaPathFollowingRuntimeService _path;
        private readonly bool _restorePathSlots;
        private readonly MobaActorRegistry _actors;
        private readonly MobaRuntimeContextService _contexts;
        private readonly MobaSkillCastRuntimeService _skills;
        private readonly SkillCastCoordinator _pipelines;
        private readonly MobaBuffStateRecoveryProvider _buffs;
        private readonly MobaContextEntityRollbackProvider _contextProvider;
        private readonly MobaSkillRuntimeRollbackProvider _skillProvider;
        private readonly MobaContinuousModifierCaptureRollbackProvider _captures;
        private readonly MobaTriggerModifierContinuousRollbackProvider _modifiers;
        private readonly MobaOwnerBlackboardRollbackProvider _owners;
        private readonly MobaAreaRuntimeService _areas;
        private readonly MobaContinuousManager _continuous;
        private readonly MobaTriggerIntervalContinuousService _intervals;
        private readonly MobaTriggerModifierContinuousService _triggerModifiers;
        private readonly Services.EntityManager.MobaEntityManager _entities;
        private readonly MobaProjectileLinkService _projectileLinks;
        private readonly IProjectileService _projectiles;
        private readonly MobaProjectileService _projectileService;
        private readonly MobaSummonService _summons;
        private readonly MobaAuthorityFrameService _authorityFrames;
        private readonly IFrameTime _frameTime;

        public MobaSkillLifecycleRollbackPreparation(IWorld world, MobaOwnerBlackboardRollbackProvider owners)
            : this(world, owners, false) { }

        internal MobaSkillLifecycleRollbackPreparation(IWorld world, MobaOwnerBlackboardRollbackProvider owners, bool restorePathSlots)
        {
            if (world?.Services == null) throw new ArgumentNullException(nameof(world));
            _owners = owners ?? throw new ArgumentNullException(nameof(owners));
            var services = world.Services;
            _frameTime = services.Resolve<IFrameTime>();
            _areas = services.Resolve<MobaAreaRuntimeService>();
            _actors = services.Resolve<MobaActorRegistry>();
            services.TryResolve(out _entities);
            services.TryResolve(out _locomotion);
            services.TryResolve(out _path);
            _restorePathSlots = restorePathSlots;
            if (_restorePathSlots && _path == null)
                throw new InvalidOperationException("Prediction Path ownership service is missing.");
            services.TryResolve(out _projectileLinks);
            services.TryResolve(out _projectiles);
            services.TryResolve(out _projectileService);
            services.TryResolve(out _summons);
            services.TryResolve(out _authorityFrames);
            _contexts = services.Resolve<MobaRuntimeContextService>();
            _skills = services.Resolve<MobaSkillCastRuntimeService>();
            _pipelines = services.Resolve<SkillCastCoordinator>();
            _buffs = services.Resolve<MobaBuffStateRecoveryProvider>();
            _continuous = services.Resolve<MobaContinuousManager>();
            _intervals = services.Resolve<MobaTriggerIntervalContinuousService>();
            _triggerModifiers = services.Resolve<MobaTriggerModifierContinuousService>();
            _contextProvider = new MobaContextEntityRollbackProvider(_contexts);
            _skillProvider = new MobaSkillRuntimeRollbackProvider(_skills);
            _captures = new MobaContinuousModifierCaptureRollbackProvider(services.Resolve<MobaContinuousManager>(),
                services.Resolve<MobaTriggerIntervalContinuousService>());
            _modifiers = new MobaTriggerModifierContinuousRollbackProvider(services.Resolve<MobaTriggerModifierContinuousService>());
        }

        public byte[] Capture(FrameIndex frame)
        {
            if (frame.Value < 0) throw new ArgumentOutOfRangeException(nameof(frame));
            var motionRoster = CaptureMotionPipelineOrders();
            _buffs.ValidateLocalLifecycleOwnership();
            var registry = _skills.ExecutionContextRegistry ?? throw new InvalidOperationException("Execution registry is unavailable.");
            var nodes = registry.CaptureLifecycleSnapshot();
            var entries = new MobaSkillExecutionContextRollbackEntry[nodes.Count];
            for (var i = 0; i < nodes.Count; i++) entries[i] = new MobaSkillExecutionContextRollbackEntry(nodes[i]);
            return MobaSkillLifecycleCheckpointCodec.Encode(new MobaSkillLifecycleCheckpoint
            {
                Format = MobaSkillLifecycleCheckpoint.FormatName, Version = MobaSkillLifecycleCheckpoint.CurrentVersion, Frame = frame.Value,
                ActorIds = new List<int>(_actors.CopyActorIdsInOrder()).ToArray(),
                Sections = new[]
                {
                    Section("context-entities", _contextProvider.Export(frame)),
                    Section("execution-contexts", MobaSkillLifecycleCheckpointCodec.Encode(new MobaExecutionRegistryCheckpoint
                    { Version = 1, NextContextId = registry.NextContextId, Nodes = MemoryPackSerializer.Serialize(entries) })),
                    Section("skill-runtime", _skillProvider.Export(frame)),
                    Section("areas", MobaSkillLifecycleCheckpointCodec.Encode(_areas.CaptureRollbackCheckpoint())),
                    Section("buffs", _buffs.ExportState(frame)),
                    Section("buff-local", MobaSkillLifecycleCheckpointCodec.Encode(_buffs.CaptureLocalRollbackEntries())),
                    Section("continuous", _captures.Export(frame)),
                    Section("trigger-modifiers", _modifiers.Export(frame)),
                    Section("pipelines", _pipelines.ExportRunnerRollbackState()),
                    Section("owner-blackboards", _owners.Export(frame)),
                    Section("continuous-local", CaptureContinuousLocal()),
                    Section("locomotion-local", MobaSkillLifecycleCheckpointCodec.Encode(CaptureLocomotionLocal())),
                    Section("motion-pipelines", MobaSkillLifecycleCheckpointCodec.Encode(motionRoster)),
                },
            });
        }

        /// <summary>
        /// 单份原地恢复始终要求当前与目标 Actor 名单相同，不借用其它恢复调用的验证结果。
        /// </summary>
        /// <summary>
        /// 校验目标并生成独立的字节副本；稍后提交时仍须重新核验当前世界。
        /// </summary>
        public MobaSkillLifecycleRestorePlan Prepare(FrameIndex frame, byte[] payload)
        {
            var targetState = MobaSkillLifecycleSnapshotIndex.Read(frame, payload);
            var prepared = PrepareCore(frame, targetState, null);
            return new MobaSkillLifecycleRestorePlan(payload, frame.Value, targetState.Checkpoint.ActorIds.Length,
                targetState.Skills.Runtimes?.Length ?? 0, prepared.Metadata.Length, prepared.BuffContinuousCount);
        }

        internal MobaSkillLifecycleSnapshotIndex PrepareSnapshot(RollbackSnapshotPreflightContext context, byte[] payload)
        {
            var checkpoint = MobaSkillLifecycleCheckpointCodec.Decode<MobaSkillLifecycleCheckpoint>(payload);
            var targetState = MobaSkillLifecycleSnapshotIndex.Read(context.Frame, checkpoint);
            if (!context.TryGetPayload(MobaEntitasEntityRollbackProvider.DefaultKey, out var entityPayload))
            {
                PrepareCore(context.Frame, targetState, null);
                return targetState;
            }

            /*
             * 标准结构恢复必须先恢复 Actor 名单及命令，再提交附属来源槽位。
             * 使用协调器本次实际执行的有效计划，不从输入条目或 Key 大小推断。
             */
            var structureKeys = new List<int>(context.StructureRestoreKeys);
            var actorsAt = structureKeys.IndexOf(MobaEntitasEntityRollbackProvider.DefaultKey);
            var commandsAt = structureKeys.IndexOf(MobaActorRollbackCommandRuntime.RollbackProviderKey);
            var lifecycleAt = structureKeys.IndexOf(MobaSkillLifecycleRollbackProvider.DefaultKey);
            if (actorsAt < 0 || commandsAt <= actorsAt || lifecycleAt <= commandsAt)
                throw new InvalidOperationException("Lifecycle requires actor roster, actor commands and lifecycle in standard structural restore order.");

            var target = MobaEntitasEntityRollbackProvider.ReadSnapshotActorIds(entityPayload.ToArray());
            var versions = MobaEntitasEntityRollbackProvider.ReadSnapshotActorEntityVersions(entityPayload.ToArray());
            var summaries = MobaEntitasComponentRollbackProvider.ReadSnapshotSummaries(
                context.RequirePayload(MobaEntitasComponentRollbackProvider.DefaultKey).ToArray(), context.Frame.Value);
            if (target.Count != checkpoint.ActorIds.Length)
                throw new InvalidOperationException("Lifecycle and Entitas target actor rosters differ.");
            var targetProjectiles = new HashSet<int>();
            var targetLaunchers = new HashSet<int>();
            var targetRetained = new HashSet<int>();
            foreach (var summary in summaries)
            {
                if (summary.ActorId <= 0) continue;
                if (summary.HasFlyingProjectile) targetProjectiles.Add(summary.ActorId);
                if (summary.HasSummonMeta && !summary.HasFlyingProjectile && !summary.HasProjectileLauncher &&
                    !_actors.Contains(summary.ActorId) &&
                    _actors.TryGetRetainedForRecovery(summary.ActorId, context.Frame.Value, out var retained) &&
                    retained.hasSummonMeta && retained.summonMeta.SummonId == summary.SummonId)
                    targetRetained.Add(summary.ActorId);
                if (summary.HasProjectileLauncher)
                {
                    if (summary.HasFlyingProjectile || summary.LauncherId <= 0 || summary.LauncherProjectileId <= 0 ||
                        summary.LauncherRootActorId <= 0 || summary.LauncherIntervalFrames < 0)
                        throw new InvalidOperationException("Lifecycle target ProjectileLauncher component summary is invalid.");
                    targetLaunchers.Add(summary.ActorId);
                }
            }
            for (var i = 0; i < checkpoint.ActorIds.Length; i++)
            {
                var id = checkpoint.ActorIds[i];
                if (!target.Contains(id) || i > 0 && checkpoint.ActorIds[i - 1] >= id ||
                    !versions.TryGetValue(id, out var version))
                    throw new InvalidOperationException("Lifecycle target actor roster or entity version differs.");
                if (_actors.TryGet(id, out _))
                {
                    if (!_actors.MatchesEntityVersion(id, version))
                        throw new InvalidOperationException("Lifecycle surviving target actor entity identity differs.");
                }
                else if (!targetProjectiles.Contains(id) && !targetLaunchers.Contains(id) && !targetRetained.Contains(id))
                    throw new InvalidOperationException("Lifecycle missing target actor is not a supported flying projectile or ProjectileLauncher or retained summon.");
            }

            ValidateLauncherSnapshot(context, targetState, summaries, targetLaunchers);

            var live = new List<int>(_actors.CopyActorIdsInOrder());
            var sameRoster = live.Count == checkpoint.ActorIds.Length;
            for (var i = 0; sameRoster && i < live.Count; i++)
                sameRoster = live[i] == checkpoint.ActorIds[i];
            if (sameRoster)
            {
                PrepareCore(context.Frame, targetState, null);
                return targetState;
            }
            if (_entities == null || !_entities.TryGetActorRollbackCommands(out var commands))
                throw new InvalidOperationException("Lifecycle actor roster projection requires the existing actor command runtime.");
            if (!context.Providers.TryGetValue(commands.StateProvider.Key, out var provider) ||
                !ReferenceEquals(provider, commands.StateProvider))
                throw new InvalidOperationException("Lifecycle projection requires the world's actor command provider.");
            var summonDiscards = commands.ProjectLiveSummonDiscards(context, versions, _summons);
            var launcherDiscards = ValidateExtraLaunchers(context, targetState, commands);
            commands.ValidateSupportedActorRosterProjection(context.Frame,
                context.RequirePayload(commands.StateProvider.Key).ToArray(), checkpoint.ActorIds, versions,
                targetProjectiles, targetLaunchers, targetRetained, summonDiscards, launcherDiscards);
            var nonProjectiles = new HashSet<int>(summonDiscards);
            nonProjectiles.UnionWith(launcherDiscards);
            ValidateExtraProjectileRelations(live, target, context, nonProjectiles, commands, targetState);
            PrepareCore(context.Frame, targetState, checkpoint.ActorIds);
            return targetState;
        }

        private void ValidateExtraProjectileRelations(List<int> live, HashSet<int> target,
            RollbackSnapshotPreflightContext context, ISet<int> summonDiscards,
            MobaActorRollbackCommandRuntime commands, MobaSkillLifecycleSnapshotIndex targetState)
        {
            var extras = new HashSet<int>();
            foreach (var id in live)
                if (!target.Contains(id) && !summonDiscards.Contains(id)) extras.Add(id);
            if (extras.Count == 0) return;
            var frame = context.Frame;
            var births = commands.ValidateLiveProjectileBirths(frame, extras,
                context.RequirePayload(commands.StateProvider.Key).ToArray());
            var targetPhysical = ProjectileRollbackProvider.ReadProjectileIds(
                context.RequirePayload(ProjectileRollbackProvider.DefaultKey).ToArray());
            var targetLinks = MobaProjectileLinkRollbackProvider.ReadLinkSnapshot(
                context.RequirePayload(MobaProjectileLinkRollbackProvider.DefaultKey).ToArray());
            var targetLinkedActors = new HashSet<int>();
            var targetLinkedProjectiles = new HashSet<int>();
            foreach (var link in targetLinks.Projectiles)
            { targetLinkedActors.Add(link.ActorId); targetLinkedProjectiles.Add(link.ProjectileId); }
            foreach (var link in targetLinks.Retired)
            { targetLinkedActors.Add(link.ActorId); targetLinkedProjectiles.Add(link.ProjectileId); }
            foreach (var link in targetLinks.Launchers) targetLinkedActors.Add(link.ActorId);
            var targetRetainedProjectiles = new HashSet<long>();
            foreach (var retain in targetState.Retains)
                if (retain.ChildKind == (int)MobaSkillRuntimeChildKind.Projectile)
                    targetRetainedProjectiles.Add(retain.ChildId);
            foreach (var id in extras)
            {
                var born = births[id].Frame.Value;
                if (_projectileLinks == null || _projectiles == null ||
                    !_projectileLinks.TryGetProjectileId(id, out var projectileId) ||
                    !_projectileLinks.TryGetActorId(projectileId, out var linkedActor) || linkedActor != id ||
                    targetLinkedActors.Contains(id) || targetLinkedProjectiles.Contains(projectileId.Value) ||
                    targetPhysical.Contains(projectileId.Value) || targetRetainedProjectiles.Contains(projectileId.Value) ||
                    !_projectileLinks.TryGetSource(projectileId, out var source) ||
                    !source.IsValid || !_actors.TryGet(id, out var actor) || !actor.isFlyingProjectileTag ||
                    !_skills.ExecutionContextRegistry.TryGet(source.SourceContextId, out var node) ||
                    node.IsEnded || node.Kind != MobaExecutionKind.ProjectileLaunch ||
                    node.CreatedFrame > born || _authorityFrames == null || born > _authorityFrames.PredictedFrame.Value ||
                    node.SourceActorId != source.SourceActorId || node.ConfigId != source.ProjectileConfigId ||
                    node.RootContextId != source.RootContextId || node.OwnerContextId != source.OwnerContextId ||
                    !HasLiveProjectileContext(node.RootContextId) || !HasLiveProjectileContext(node.OwnerContextId) ||
                    node.ParentContextId != 0 && !HasLiveProjectileContext(node.ParentContextId))
                    throw new InvalidOperationException("Extra projectile has incomplete physical or execution source relationships. " +
                        DescribeExtraProjectile(id, frame));
                if (_projectiles.TryGetRuntimeState(projectileId, out var physical))
                {
                    if (physical.SpawnFrame != born || physical.RootActorId != source.SourceActorId)
                        throw new InvalidOperationException("Extra active projectile does not match its journal birth or root actor.");
                }
                else ValidatePendingProjectileExit(actor, source, born);
                if (!source.SkillRuntimeHandle.IsValid)
                {
                    if (_projectileLinks.TryGetRetain(projectileId, out _))
                        throw new InvalidOperationException("Extra projectile without a runtime has an unexpected retain.");
                    continue;
                }
                if (!_skills.TryGet(source.SkillRuntimeHandle, out var runtime) ||
                    runtime.RootContextId != source.RootContextId)
                    throw new InvalidOperationException("Extra projectile has no same-generation parent runtime.");
                if (!_projectileLinks.TryGetRetain(projectileId, out var retain) ||
                    !retain.Runtime.Equals(source.SkillRuntimeHandle) ||
                    retain.Child.Kind != MobaSkillRuntimeChildKind.Projectile || retain.Child.ChildId != projectileId.Value ||
                    retain.Child.ContextId != source.SourceContextId || retain.Child.ConfigId != source.ProjectileConfigId ||
                    !_skills.TryFindRetain(retain.Runtime, retain.Child, out var actual) || !actual.Equals(retain) ||
                    actual.Child.ContextId != retain.Child.ContextId || actual.Child.ConfigId != retain.Child.ConfigId)
                    throw new InvalidOperationException("Extra projectile has an invalid SkillRuntime retain relationship.");
            }
        }

        private bool HasLiveProjectileContext(long id) =>
            _skills.ExecutionContextRegistry.TryGet(id, out _);

        /*
         * 仅证明目标中不存在的额外弹体仍在确认等待窗口，不重建无物理的目标壳。
         * 正常退出、来源释放与通知都留给原 System；恢复只由逆命令和原 Provider 撤下。
         */
        private void ValidatePendingProjectileExit(global::ActorEntity actor, ProjectileSourceContext source, int born)
        {
            if (_authorityFrames == null || !_authorityFrames.TryGetFrames(out var confirmed, out var predicted) ||
                !actor.hasActorDespawnRequest)
                throw new InvalidOperationException("Extra exited projectile has no authority frames or despawn request.");
            var request = actor.actorDespawnRequest;
            if (request.RequestFrame < born || request.RequestFrame > predicted.Value ||
                request.MinConfirmedFrame < request.RequestFrame || request.MinConfirmedFrame > predicted.Value ||
                confirmed.Value >= request.MinConfirmedFrame ||
                request.Reason != ActorDespawnReason.ProjectileExpired && request.Reason != ActorDespawnReason.ProjectileHitOrExit ||
                request.SourceActorId != source.SourceActorId || request.SourceContextId != source.SourceContextId)
                throw new InvalidOperationException("Extra exited projectile has an invalid pending-confirmation relationship.");
        }

        /// <summary>
        /// 只读报告预检拒绝时的当前关系；诊断信息不作为恢复资格或历史状态。
        /// </summary>
        private string DescribeExtraProjectile(int actorId, FrameIndex frame)
        {
            var linked = _projectileLinks != null && _projectileLinks.TryGetProjectileId(actorId, out _);
            if (!linked || _projectiles == null) return $"actor={actorId}, targetFrame={frame.Value}, linked={linked}, service={_projectiles != null}";
            _projectileLinks.TryGetProjectileId(actorId, out var projectileId);
            var physicalExists = _projectiles.TryGetRuntimeState(projectileId, out var physical);
            var sourceExists = _projectileLinks.TryGetSource(projectileId, out var source);
            var nodeExists = _skills.ExecutionContextRegistry.TryGet(source.SourceContextId, out var node);
            var retainExists = _projectileLinks.TryGetRetain(projectileId, out var retain);
            var retainMatches = retainExists && _skills.TryFindRetain(retain.Runtime, retain.Child, out var actualRetain) &&
                actualRetain.Equals(retain) && actualRetain.Child.ContextId == retain.Child.ContextId &&
                actualRetain.Child.ConfigId == retain.Child.ConfigId;
            var reverseMatches = _projectileLinks.TryGetActorId(projectileId, out var reverseActor) && reverseActor == actorId;
            _actors.TryGet(actorId, out var actor);
            var request = actor?.hasActorDespawnRequest == true ? actor.actorDespawnRequest : null;
            var journal = _entities != null && _entities.TryGetActorRollbackCommands(out var commands)
                ? commands.DescribeActorRollbackEvidence(actorId) : "journal=missing";
            return $"actor={actorId}, targetFrame={frame.Value}, projectile={projectileId.Value}, " +
                $"physical={physicalExists}, spawn={(physicalExists ? physical.SpawnFrame : -1)}, reverseLink={reverseMatches}, source={sourceExists}, context={source.SourceContextId}, " +
                $"node={nodeExists}, kind={node.Kind}, born={node.CreatedFrame}, ended={node.IsEnded}/{node.EndedFrame}, " +
                $"runtime={source.SkillRuntimeHandle.RuntimeId}/{source.SkillRuntimeHandle.Generation}, retain={retainExists}/{retain.RetainId}, retainMatches={retainMatches}, " +
                $"flying={actor?.isFlyingProjectileTag}, despawn={request != null}, request={request?.RequestFrame}/{request?.MinConfirmedFrame}/{request?.Reason}, " +
                $"requestSource={request?.SourceActorId}/{request?.SourceContextId}, confirmed={_authorityFrames?.ConfirmedFrame.Value}, {journal}";
        }

        private (TargetState Target, SkillCastCoordinator.PreparedRunnerRollback Runners,
            MobaAreaRuntimeRollbackCheckpoint Areas, MobaContextEntityRollbackPayload Contexts,
            MobaBuffLocalRollbackEntry[] Metadata, int BuffContinuousCount) PrepareCore(
            FrameIndex frame, MobaSkillLifecycleSnapshotIndex targetState, int[] projectedActors,
            bool allowRetractedLaunchers = false)
        {
            ValidateCurrentMotionSourceCoverage();
            _buffs.ValidateLocalLifecycleOwnership();
            var checkpoint = targetState.Checkpoint;
            var sections = targetState.Sections;
            var liveActors = projectedActors == null
                ? new List<int>(_actors.CopyActorIdsInOrder()) : new List<int>(projectedActors);
            if (checkpoint.ActorIds.Length != liveActors.Count) throw new InvalidOperationException($"Lifecycle rollback requires the same actor roster. target=[{string.Join(",", checkpoint.ActorIds)}], live=[{string.Join(",", liveActors)}].");
            for (var i = 0; i < liveActors.Count; i++)
                if (checkpoint.ActorIds[i] <= 0 || checkpoint.ActorIds[i] != liveActors[i])
                    throw new InvalidOperationException($"Lifecycle rollback requires the same actor roster. target=[{string.Join(",", checkpoint.ActorIds)}], live=[{string.Join(",", liveActors)}].");
            if (projectedActors == null) _owners.ValidateImport(frame, sections["owner-blackboards"]);
            else _owners.ValidateImportForProjectedActors(sections["owner-blackboards"], projectedActors);

            targetState.ValidateLiveExecution(_skills.ExecutionContextRegistry);
            var nodes = targetState.Contexts;
            var local = targetState.LocalSkills;
            var skills = targetState.Skills;
            _skillProvider.ValidateRuntimeState(in skills);
            var areas = MobaSkillLifecycleCheckpointCodec.Decode<MobaAreaRuntimeRollbackCheckpoint>(sections["areas"]);
            ValidateAreas(areas, targetState, frame);
            // Validate Blackboard slots and runtime value representation in isolation.
            new MobaSkillRuntimeRollbackProvider(new MobaSkillCastRuntimeService()).ImportState(frame, local.RuntimeState);

            var contexts = MemoryPackSerializer.Deserialize<MobaContextEntityRollbackPayload>(sections["context-entities"]);
            if (contexts.Version != 1 || contexts.NextEntityId < 1 || contexts.EntityIds == null)
                throw new InvalidOperationException("Invalid lifecycle context entity checkpoint.");
            var contextIds = new HashSet<long>();
            foreach (var id in contexts.EntityIds)
                if (id <= 0 || id >= contexts.NextEntityId || !contextIds.Add(id))
                    throw new InvalidOperationException("Invalid or duplicate target context entity.");
            var metadata = MobaSkillLifecycleCheckpointCodec.Decode<MobaBuffLocalRollbackEntry[]>(sections["buff-local"]);
            var staged = _buffs.PrepareLocalRollback(sections["buffs"], metadata, skills, nodes, contextIds);
            var buffState = MemoryPackSerializer.Deserialize<MobaBuffStateRecoveryPayload>(sections["buffs"]);
            var ownedContextIds = new HashSet<long>();
            foreach (var buff in buffState.Entries ?? Array.Empty<MobaBuffStateRecoveryEntry>())
                if (buff.RuntimeContextId != 0) ownedContextIds.Add(buff.RuntimeContextId);
            // Only the group's declared Buff contexts can be reconstructed. Unknown contexts stay strict.
            foreach (var id in contextIds)
                if (!ownedContextIds.Contains(id) && !_contexts.Registry.Exists(id))
                    throw new InvalidOperationException("A target context outside Buff lifecycle ownership is missing.");

            _modifiers.ValidateImport(frame, sections["trigger-modifiers"]);
            var pipelines = _pipelines.PrepareRunnerRollbackState(sections["pipelines"]);
            ValidateRunners(sections["pipelines"], targetState);
            var target = PrepareTarget(frame, targetState, staged, checkpoint.ActorIds, allowRetractedLaunchers);
            return (target, pipelines, areas, contexts, metadata, staged.Count);
        }

        private static void ValidateAreas(
            MobaAreaRuntimeRollbackCheckpoint state,
            MobaSkillLifecycleSnapshotIndex target, FrameIndex frame)
        {
            var skills = target.Skills;
            var nodes = target.Contexts;
            var actors = target.ActorIds;
            if (state == null || state.Version != 1 || state.Areas == null || state.DelayedAreaIds == null)
                throw new InvalidOperationException("Invalid lifecycle Area checkpoint.");

            var areas = new Dictionary<int, MobaAreaRuntimeRollbackEntry>();
            var matchedAreaRetains = new HashSet<long>();
            foreach (var area in state.Areas)
            {
                if (area == null || area.AreaId <= 0 || area.TemplateId <= 0 || area.OwnerActorId <= 0 ||
                    !actors.Contains(area.OwnerActorId) || area.SpawnFrame < 0 || area.SpawnFrame > frame.Value ||
                    area.DelayTriggerFrame < area.SpawnFrame || area.SourceContextId <= 0 || area.RootContextId <= 0 || area.OwnerContextId <= 0 ||
                    area.ShapeKind < 0 || area.ShapeKind > 3 || area.Radius < 0f || area.InnerRadius < 0f || area.InnerRadius > area.Radius ||
                    area.HalfAngleDeg < 0f || area.HalfAngleDeg > 180f || area.Width < 0f || area.Length < 0f || area.MaxTargets < 0 ||
                    !AbilityKit.Demo.Moba.Services.Area.MobaAreaClaimQualification.IsValidMask(area.ClaimUnitSubTypeMask) ||
                    !IsFinite(area.CenterX) || !IsFinite(area.CenterY) || !IsFinite(area.CenterZ) || !IsFinite(area.Radius) ||
                    !IsFinite(area.InnerRadius) || !IsFinite(area.ForwardX) || !IsFinite(area.ForwardY) || !IsFinite(area.ForwardZ) ||
                    !IsFinite(area.HalfAngleDeg) || !IsFinite(area.Width) || !IsFinite(area.Length) ||
                    !areas.TryAdd(area.AreaId, area))
                    throw new InvalidOperationException("Invalid or duplicate lifecycle Area identity or geometry.");

                if (!nodes.TryGetValue(area.SourceContextId, out var source) || source.IsEnded ||
                    source.Kind != MobaExecutionKind.AreaSpawn || source.ConfigId != area.TemplateId ||
                    source.SourceActorId != area.OwnerActorId || source.RootContextId != area.RootContextId ||
                    source.OwnerContextId != area.OwnerContextId)
                    throw new InvalidOperationException("Lifecycle Area source context is missing or mismatched.");

                var hasRuntime = area.SkillRuntimeId != 0 || area.SkillRuntimeGeneration != 0 || area.SkillRuntimeRootContextId != 0;
                if (!hasRuntime) continue;
                if (area.SkillRuntimeId <= 0 || area.SkillRuntimeGeneration <= 0 ||
                    area.SkillRuntimeRootContextId != area.RootContextId)
                    throw new InvalidOperationException("Lifecycle Area SkillRuntime handle is incomplete or mismatched.");

                var handle = new MobaSkillCastRuntimeHandle(area.SkillRuntimeId,
                    area.SkillRuntimeGeneration, area.SkillRuntimeRootContextId);
                var retain = target.RequireOwnedChild(in handle, MobaSkillRuntimeChildKind.Area,
                    area.AreaId, area.SourceContextId, area.TemplateId);
                matchedAreaRetains.Add(retain.RetainId);
            }

            var delayed = new HashSet<int>();
            foreach (var areaId in state.DelayedAreaIds)
                if (!areas.ContainsKey(areaId) || !delayed.Add(areaId))
                    throw new InvalidOperationException("Lifecycle Area delay state references a missing or duplicate Area.");

            foreach (var retain in skills.Retains)
                if (retain.ChildKind == (int)MobaSkillRuntimeChildKind.Area && !matchedAreaRetains.Contains(retain.RetainId))
                    throw new InvalidOperationException("Lifecycle SkillRuntime Area retain has no active Area metadata.");
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void ValidateRunners(byte[] payload, MobaSkillLifecycleSnapshotIndex target)
        {
            var nodes = target.Contexts;
            var runners = SkillRunnerRollbackCodec.Deserialize(payload);
            foreach (var runner in runners.Entries)
            {
                var handle = new MobaSkillCastRuntimeHandle(runner.RuntimeId, runner.RuntimeGeneration, runner.RootContextId);
                var runtime = target.RequireRuntime(in handle);
                if (runtime.CasterActorId != runner.ActorId || runtime.SkillId != runner.SkillId ||
                    runtime.Sequence != runner.Sequence || runner.PhaseContextId != 0 &&
                    (!nodes.TryGetValue(runner.PhaseContextId, out var phase) || phase.IsEnded ||
                     phase.Kind != MobaExecutionKind.SkillPhase || phase.RootContextId != runner.RootContextId))
                    throw new InvalidOperationException("Lifecycle runner parent runtime or phase context is missing.");
            }
        }

        private static MobaSkillLifecycleSection Section(string name, byte[] payload) =>
            new MobaSkillLifecycleSection { Name = name, Payload = payload };
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Continuous;
using AbilityKit.Core.Logging;
using AbilityKit.Deterministic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.GameplayTags;

namespace AbilityKit.Demo.Moba.Services.Motion
{
    public readonly struct MobaMotionContinuousIdentity
    {
        public MobaMotionContinuousIdentity(string kind, int configId, int sourceActorId,
            int targetActorId, int ownerActorId, long sourceContextId, MobaContextSourceView source, int bornFrame = 0)
        {
            Kind = kind;
            ConfigId = configId;
            SourceActorId = sourceActorId;
            TargetActorId = targetActorId;
            OwnerActorId = ownerActorId;
            SourceContextId = sourceContextId;
            Source = source;
            BornFrame = bornFrame;
        }

        public string Kind { get; }
        public int ConfigId { get; }
        public int SourceActorId { get; }
        public int TargetActorId { get; }
        public int OwnerActorId { get; }
        public long SourceContextId { get; }
        public MobaContextSourceView Source { get; }
        /// <summary>
        /// 运动实例实际创建的世界帧；零值表示调用方未提供出生证明。
        /// 来源上下文可能更早创建，不能用其 Frame 替代运动出生帧。
        /// </summary>
        public int BornFrame { get; }
    }

    public readonly struct MobaMotionContinuousResolvedConfig
    {
        public MobaMotionContinuousResolvedConfig(int configId, float durationSeconds,
            ContinuousTagRequirements requirements, IReadOnlyList<IMobaContinuousModifierSpec> modifiers,
            IReadOnlyList<int> triggerIds, float intervalSeconds, IReadOnlyList<int> intervalTriggerIds)
        {
            ConfigId = configId;
            DurationSeconds = durationSeconds;
            Requirements = requirements;
            Modifiers = modifiers;
            TriggerIds = triggerIds;
            IntervalSeconds = intervalSeconds;
            IntervalTriggerIds = intervalTriggerIds;
        }

        public int ConfigId { get; }
        public float DurationSeconds { get; }
        public ContinuousTagRequirements Requirements { get; }
        public IReadOnlyList<IMobaContinuousModifierSpec> Modifiers { get; }
        public IReadOnlyList<int> TriggerIds { get; }
        public float IntervalSeconds { get; }
        public IReadOnlyList<int> IntervalTriggerIds { get; }
    }

    public readonly struct MobaMotionContinuousDependencies
    {
        public MobaMotionContinuousDependencies(MobaActorRegistry actors, IMotionSource motionSource,
            MobaMotionHitTriggerRuntime hitTriggerRuntime,
            MobaMotionLandingTriggerRuntime landingTriggerRuntime,
            MobaMotionLandingTriggerService landingTriggerService)
        {
            Actors = actors;
            MotionSource = motionSource;
            HitTriggerRuntime = hitTriggerRuntime;
            LandingTriggerRuntime = landingTriggerRuntime;
            LandingTriggerService = landingTriggerService;
        }

        public MobaActorRegistry Actors { get; }
        public IMotionSource MotionSource { get; }
        public MobaMotionHitTriggerRuntime HitTriggerRuntime { get; }
        public MobaMotionLandingTriggerRuntime LandingTriggerRuntime { get; }
        public MobaMotionLandingTriggerService LandingTriggerService { get; }
    }

    public sealed class MobaMotionContinuousRuntime : MobaContinuousRuntimeBase,
        IMobaTickableContinuous,
        IMobaContinuousIntervalState,
        IMobaContinuousRuntimeStateSync,
        IMobaContinuousRuntimeDebugSource,
        IMobaContinuousExecutionContextProvider,
        IMobaContinuousExecutionBlockedHandler
    {
        private readonly MobaMotionContinuousConfig _config;
        private readonly MobaContextSourceView _source;
        private readonly MobaActorRegistry _actors;
        private readonly IMotionSource _motionSource;
        private readonly MobaMotionHitTriggerRuntime _hitTriggerRuntime;
        private readonly MobaMotionLandingTriggerRuntime _landingTriggerRuntime;
        private readonly MobaMotionLandingTriggerService _landingTriggerService;
        private bool _sourceAdded;
        private bool _sourceStopped;
        private bool _landingTriggered;

        public MobaMotionContinuousRuntime(
            in MobaMotionContinuousIdentity identity,
            in MobaMotionContinuousResolvedConfig config,
            in MobaMotionContinuousDependencies dependencies)
        {
            Kind = string.IsNullOrEmpty(identity.Kind) ? "MotionContinuous" : identity.Kind;
            ConfigId = config.ConfigId;
            SourceActorId = identity.SourceActorId;
            TargetActorId = identity.TargetActorId > 0 ? identity.TargetActorId : identity.SourceActorId;
            OwnerActorId = identity.OwnerActorId > 0 ? identity.OwnerActorId : TargetActorId;
            SourceContextId = identity.SourceContextId;
            BornFrame = identity.BornFrame;
            _actors = dependencies.Actors;
            _motionSource = dependencies.MotionSource;
            if (_motionSource is MobaCollisionDashMotionSource collisionDash) collisionDash.Bind(this);
            _source = identity.Source;
            _hitTriggerRuntime = dependencies.HitTriggerRuntime;
            _landingTriggerRuntime = dependencies.LandingTriggerRuntime;
            _landingTriggerService = dependencies.LandingTriggerService;
            _config = new MobaMotionContinuousConfig(
                this,
                config.DurationSeconds,
                config.Requirements ?? new ContinuousTagRequirements(),
                config.Modifiers,
                config.TriggerIds,
                config.IntervalSeconds,
                config.IntervalTriggerIds);
            IntervalRemainingSeconds = _config.IntervalSeconds;
        }

        public string Kind { get; }
        public int ConfigId { get; }
        public int SourceActorId { get; }
        public int TargetActorId { get; }
        public int OwnerActorId { get; }
        public long SourceContextId { get; }
        public int ModifierSourceId => AllocatedModifierSourceId;
        /// <summary>
        /// 冻结的实例出生帧，用于证明预测检查点之后新增的运动。
        /// </summary>
        public int BornFrame { get; }
        public override IContinuousConfig Config => _config;

        // Read-only access for the joint lifecycle owner; never used to reconstruct a source.
        internal IMotionSource LocalMotionSource => _motionSource;
        private MotionPipeline _addedPipeline;

        /// <summary>
        /// 捕获独立候选可以重建的活动运动，只接受无额外持续效果的定量位移与碰撞终止位移。
        /// 截面不持有原世界实体、管线或回调服务。
        /// </summary>
        internal StateSyncMotion CaptureStateSyncMotion()
        {
            var requirements = _config.TagRequirements;
            if (!IsActive || !_sourceAdded || _sourceStopped || _landingTriggered || _landingTriggerRuntime.IsValid ||
                !_motionSource.IsActive || _addedPipeline == null || !_addedPipeline.ContainsSource(_motionSource) ||
                !_actors.TryGet(OwnerActorId, out var actor) || !actor.hasMotion || actor.motion.Pipeline != _addedPipeline ||
                ModifierSourceId <= 0 || !_config.DurationSeconds.HasValue || _config.Modifiers.Count != 0 ||
                _config.TriggerIds.Count != 0 || _config.IntervalSeconds != 0f || _config.IntervalEffectIds.Count != 0 ||
                _config.Stack != 1 || _config.MaxStack != 1 || requirements == null ||
                (requirements.ApplicationTags?.Count ?? 0) != 0 || requirements.ExecutionBlockedResultMask != 0 ||
                HasRequirements(requirements.ActivationRequired) || HasRequirements(requirements.RemovalRequired) ||
                HasRequirements(requirements.OngoingRequired))
                throw new InvalidOperationException("活动运动包含未覆盖的持续效果或所有权。");

            if (_motionSource is MobaCollisionDashMotionSource dash)
                return new StateSyncMotion(this, dash.CaptureExactMotion(), dash.Callback, true, dash.HitClaimed);
            if (_motionSource is FixedDeltaMotionSource delta && !_hitTriggerRuntime.IsValid)
                return new StateSyncMotion(this, delta.CaptureExactState(), default, false, false);
            throw new InvalidOperationException("活动运动来源不支持独立重建。");
        }

        private static bool HasRequirements(GameplayTagRequirements requirements) =>
            ((requirements.Required?.Count ?? 0) != 0 || (requirements.Blocked?.Count ?? 0) != 0);

        /// <summary>
        /// 表示受管运动的冻结配置、来源身份与进度；仅用于本地状态同步候选装配。
        /// </summary>
        internal readonly struct StateSyncMotion
        {
            internal readonly MobaMotionContinuousIdentity Identity;
            internal readonly int ModifierSourceId;
            internal readonly FixedDeltaMotionExactState Motion;
            internal readonly MobaMotionHitTriggerRuntime Hit;
            private readonly long _elapsedRaw;
            private readonly float _duration;
            private readonly bool _collisionDash, _hitClaimed;

            internal StateSyncMotion(MobaMotionContinuousRuntime runtime, FixedDeltaMotionExactState motion,
                MobaMotionHitTriggerRuntime hit, bool collisionDash, bool hitClaimed)
            {
                Identity = new MobaMotionContinuousIdentity(runtime.Kind, runtime.ConfigId, runtime.SourceActorId,
                    runtime.TargetActorId, runtime.OwnerActorId, runtime.SourceContextId, runtime._source, runtime.BornFrame);
                ModifierSourceId = runtime.ModifierSourceId;
                Motion = motion;
                Hit = hit;
                _duration = runtime._config.DurationSeconds.Value;
                _elapsedRaw = runtime.ElapsedRaw;
                _collisionDash = collisionDash;
                _hitClaimed = hitClaimed;
            }

            /// <summary>
            /// 创建并静默绑定候选来源；注册顺序和仲裁顺序由截面拥有者统一安装。
            /// </summary>
            internal MobaMotionContinuousRuntime Rebuild(MobaActorRegistry actors, MotionPipeline pipeline)
            {
                if (!Motion.Active || _hitClaimed || (!_collisionDash && Hit.IsValid))
                    throw new InvalidOperationException("活动运动的终结状态无效。");
                var inner = new FixedDeltaMotionSource(Motion.Velocity, Fixed64.FromRaw(Motion.DurationRaw).ToSingle(),
                    Motion.Priority, Motion.GroupId, Motion.Stacking, Motion.CollisionPolicy, Motion.HasCollisionPolicy,
                    Motion.CompletionCollisionPolicy, Motion.HasCompletionCollisionPolicy);
                inner.RestoreExactState(in Motion);
                IMotionSource source = inner;
                if (_collisionDash)
                {
                    var dash = new MobaCollisionDashMotionSource(inner, Hit);
                    dash.RestoreHitClaim(_hitClaimed);
                    source = dash;
                }
                var config = new MobaMotionContinuousResolvedConfig(Identity.ConfigId, _duration, null, null, null, 0f, null);
                var dependencies = new MobaMotionContinuousDependencies(actors, source, Hit, default, null);
                var runtime = new MobaMotionContinuousRuntime(in Identity, in config, in dependencies);
                runtime.AssignModifierSourceId(ModifierSourceId);
                runtime.RestoreLocalLifecycle(ContinuousState.Active, _elapsedRaw, 0);
                runtime._addedPipeline = pipeline;
                runtime._sourceAdded = true;
                return runtime;
            }
        }

        internal void ValidateLocalMotionBinding()
        {
            if (!(_motionSource is FixedDeltaMotionSource) && !(_motionSource is MobaCollisionDashMotionSource))
                throw new InvalidOperationException($"Unsupported managed Motion source: {_motionSource?.GetType().FullName ?? "null"}.");
            if (_motionSource is MobaCollisionDashMotionSource dash && !dash.HasLocalOwner(this, in _hitTriggerRuntime))
                throw new InvalidOperationException("Collision dash owner, callback or terminal latch differs from its active Continuous.");
            if (!IsActive || !_sourceAdded || _sourceStopped || _landingTriggered || !_motionSource.IsActive ||
                _actors == null || !_actors.TryGet(OwnerActorId, out var actor) || !actor.hasMotion ||
                !actor.motion.Initialized || actor.motion.Pipeline == null ||
                !ReferenceEquals(_addedPipeline, actor.motion.Pipeline) || !_addedPipeline.ContainsSource(_motionSource))
                throw new InvalidOperationException("Managed Motion requires the same active source bound to its original owner Pipeline.");
        }

        protected override bool OnActivating()
        {
            if (_actors == null || _motionSource == null || OwnerActorId <= 0)
            {
                Log.Warning($"[MobaMotionContinuousRuntime] activate rejected. kind={Kind}, owner={OwnerActorId}, hasActors={_actors != null}, hasSource={_motionSource != null}");
                return false;
            }

            if (!_actors.TryGet(OwnerActorId, out var entity) || entity == null || !entity.hasMotion)
            {
                Log.Warning($"[MobaMotionContinuousRuntime] activate rejected. kind={Kind}, owner={OwnerActorId}, actorFound={entity != null}, hasMotion={entity != null && entity.hasMotion}");
                return false;
            }

            var motion = entity.motion;
            if (!motion.Initialized || motion.Pipeline == null)
            {
                Log.Warning($"[MobaMotionContinuousRuntime] activate rejected. kind={Kind}, owner={OwnerActorId}, initialized={motion.Initialized}, hasPipeline={motion.Pipeline != null}");
                return false;
            }

            motion.Pipeline.AddSource(_motionSource);
            _addedPipeline = motion.Pipeline;
            _sourceAdded = true;
            Log.Info($"[MobaMotionContinuousRuntime] source added. kind={Kind}, owner={OwnerActorId}, sourceActive={_motionSource.IsActive}");

            if (_hitTriggerRuntime.IsValid && !(_motionSource is MobaCollisionDashMotionSource))
            {
                entity.ReplaceMotion(
                    motion.Pipeline,
                    motion.State,
                    motion.Output,
                    motion.Solver,
                    motion.Policy,
                    motion.Events,
                    motion.Initialized,
                    _hitTriggerRuntime);
            }

            return true;
        }

        protected override void OnPaused()
        {
            End(ContinuousEndReason.Interrupted);
        }

        protected override void OnEnding(ContinuousEndReason reason)
        {
            StopMotionSource();
        }

        public void OnExecutionBlocked()
        {
            End(ContinuousEndReason.Interrupted);
        }

        public void TickManaged(float deltaTimeSeconds)
        {
            if (!IsActive || deltaTimeSeconds <= 0f) return;

            AdvanceElapsed(deltaTimeSeconds);

            if (_motionSource == null || !_motionSource.IsActive)
            {
                TryExecuteLandingTriggers();
                End(ContinuousEndReason.Completed);
            }
        }

        public void SyncManagedState()
        {
            if (!IsActive) return;
            if (_motionSource == null || !_motionSource.IsActive)
            {
                TryExecuteLandingTriggers();
                End(ContinuousEndReason.Completed);
            }
        }

        public bool TryGetRuntimeDebugInfo(out MobaContinuousRuntimeDebugInfo info)
        {
            TryGetContextSource(out var source);
            var sourceContextId = source.SourceContextId != 0 ? source.SourceContextId : SourceContextId;
            info = new MobaContinuousRuntimeDebugInfo(
                Kind,
                ConfigId,
                SourceActorId,
                TargetActorId,
                sourceContextId,
                source.ParentContextId,
                source.RootContextId,
                source.OwnerContextId,
                source.SkillRuntimeHandle,
                source);
            return ConfigId != 0 || SourceActorId > 0 || TargetActorId > 0 || sourceContextId != 0;
        }

        public bool TryGetCombatExecutionContext(out MobaCombatExecutionContext context)
        {
            context = default;
            if (!TryGetContextSource(out var source) || !source.HasExecutionSource)
            {
                return false;
            }

            var combatSource = new MobaCombatContextSource(
                source.ContextKind != EffectContextKind.Unknown ? source.ContextKind : EffectContextKind.ContinuousPeriodic,
                source.ExecutionKind != MobaExecutionKind.None ? source.ExecutionKind : MobaExecutionKind.EffectExecution,
                source.SourceActorId != 0 ? source.SourceActorId : SourceActorId,
                source.TargetActorId != 0 ? source.TargetActorId : TargetActorId,
                source.SourceContextId != 0 ? source.SourceContextId : SourceContextId,
                source.RootContextId != 0 ? source.RootContextId : source.SourceContextId,
                source.OwnerContextId != 0 ? source.OwnerContextId : source.SourceContextId,
                source.ConfigId != 0 ? source.ConfigId : ConfigId,
                source.TriggerId,
                source.Frame,
                source.SkillRuntimeHandle,
                source.RuntimeKind ?? Kind,
                source.RuntimeConfigId != 0 ? source.RuntimeConfigId : ConfigId,
                true);
            context = MobaCombatContextBuilder.FromSource(this, in combatSource);
            return context.HasExecutionSource;
        }

        public bool TryGetContextSource(out MobaContextSourceView source)
        {
            if (_source.IsValid)
            {
                source = new MobaContextSourceView(
                    MobaContextSourceResolveKind.DirectProvider,
                    MobaContextSourceBoundary.LiveRuntime,
                    _source.ContextKind != EffectContextKind.Unknown ? _source.ContextKind : EffectContextKind.ContinuousPeriodic,
                    _source.ExecutionKind != MobaExecutionKind.None ? _source.ExecutionKind : MobaExecutionKind.EffectExecution,
                    _source.SourceActorId != 0 ? _source.SourceActorId : SourceActorId,
                    _source.TargetActorId != 0 ? _source.TargetActorId : TargetActorId,
                    _source.SourceContextId != 0 ? _source.SourceContextId : SourceContextId,
                    _source.ParentContextId,
                    _source.RootContextId,
                    _source.OwnerContextId,
                    _source.ConfigId != 0 ? _source.ConfigId : ConfigId,
                    _source.TriggerId,
                    _source.Frame,
                    Kind,
                    ConfigId,
                    true,
                    _source.SkillRuntimeHandle);
                return source.IsValid;
            }

            var origin = new MobaGameplayOrigin(
                SourceActorId,
                TargetActorId,
                MobaExecutionKind.EffectExecution,
                ConfigId,
                SourceContextId,
                SourceContextId,
                SourceContextId,
                SourceContextId);
            var lineageContext = origin.ToLineageContext(EffectContextKind.ContinuousPeriodic);
            source = MobaContextSourceView.FromLineage(
                in lineageContext,
                MobaContextSourceResolveKind.DirectProvider,
                MobaContextSourceBoundary.LiveRuntime,
                default,
                true,
                Kind,
                ConfigId);
            return source.IsValid;
        }

        private void TryExecuteLandingTriggers()
        {
            if (_landingTriggered || !_landingTriggerRuntime.IsValid)
            {
                return;
            }

            _landingTriggered = true;
            if (_actors == null || !_actors.TryGet(OwnerActorId, out var entity) || entity == null)
            {
                return;
            }

            if (entity.hasTransform)
            {
                Log.Info($"[MobaMotionContinuousRuntime] landing completed. kind={Kind}, owner={OwnerActorId}, position={entity.transform.Value.Position}, triggers={_landingTriggerRuntime.TriggerIds.Count}");
            }

            if (_landingTriggerService == null)
            {
                Log.Warning($"[MobaMotionContinuousRuntime] landing trigger skipped. kind={Kind}, owner={OwnerActorId}, reason=missing service");
                return;
            }

            _landingTriggerService.TryExecute(in _landingTriggerRuntime);
        }

        private void StopMotionSource()
        {
            if (_sourceStopped) return;
            _sourceStopped = true;

            _motionSource?.Cancel();

            if (!_sourceAdded || _actors == null || OwnerActorId <= 0)
            {
                return;
            }

            if (!_actors.TryGet(OwnerActorId, out var entity) || entity == null || !entity.hasMotion)
            {
                return;
            }

            var motion = entity.motion;
            motion.Pipeline?.RemoveSource(_motionSource);
        }

        private sealed class MobaMotionContinuousConfig : MobaContinuousConfigBase, IMobaContinuousOwnerBoundTriggerConfig
        {
            private readonly MobaMotionContinuousRuntime _runtime;
            private readonly IReadOnlyList<int> _triggerIds;
            private readonly float _intervalSeconds;
            private readonly IReadOnlyList<int> _intervalTriggerIds;

            public MobaMotionContinuousConfig(
                MobaMotionContinuousRuntime runtime,
                float durationSeconds,
                ContinuousTagRequirements requirements,
                IReadOnlyList<IMobaContinuousModifierSpec> modifiers,
                IReadOnlyList<int> triggerIds,
                float intervalSeconds,
                IReadOnlyList<int> intervalTriggerIds)
                : base(durationSeconds, requirements, modifiers)
            {
                _runtime = runtime;
                _triggerIds = triggerIds ?? Array.Empty<int>();
                _intervalSeconds = intervalSeconds;
                _intervalTriggerIds = intervalTriggerIds ?? Array.Empty<int>();
            }

            public override string Id => $"motion_continuous:{_runtime.Kind}:{_runtime.OwnerActorId}:{_runtime.SourceActorId}:{_runtime.TargetActorId}:{_runtime.ConfigId}:{_runtime.SourceContextId}";
            public override long OwnerId => _runtime.OwnerActorId;
            public override int OwnerActorId => _runtime.OwnerActorId;
            public override int ModifierSourceId => _runtime.ModifierSourceId;
            public override GameplayTagSource TagSource => CreateSource(_runtime);
            public override float IntervalSeconds => _intervalSeconds;
            public override IReadOnlyList<int> IntervalEffectIds => _intervalTriggerIds;
            public IReadOnlyList<int> TriggerIds => _triggerIds;

            private static GameplayTagSource CreateSource(MobaMotionContinuousRuntime runtime)
            {
                if (runtime == null) return GameplayTagSource.System;
                if (runtime.SourceContextId != 0) return new GameplayTagSource(runtime.SourceContextId);
                if (runtime.OwnerActorId != 0) return new GameplayTagSource(runtime.OwnerActorId);
                return GameplayTagSource.System;
            }
        }
    }
}

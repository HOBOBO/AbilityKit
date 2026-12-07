using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Services.Projectile;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 同一诊断会话帧末的有效实例回调，不包含已经发生的瞬时调用。
    /// </summary>
    public sealed class MobaBattleTriggerCallbackSnapshot
    {
        internal MobaBattleTriggerCallbackSnapshot(BattleDiagnosticSessionScope scope, int frame, bool continuousAvailable,
            bool projectileAvailable, bool areaAvailable, List<Callback> rows, Dictionary<long, Host> owners)
        {
            Scope = scope;
            Frame = frame;
            ContinuousAvailable = continuousAvailable;
            ProjectileAvailable = projectileAvailable;
            AreaAvailable = areaAvailable;
            Rows = Array.AsReadOnly(rows.ToArray());
            Owners = new ReadOnlyDictionary<long, Host>(new Dictionary<long, Host>(owners));
        }

        public BattleDiagnosticSessionScope Scope { get; }
        public int Frame { get; }
        public bool ContinuousAvailable { get; }
        public bool ProjectileAvailable { get; }
        public bool AreaAvailable { get; }
        public IReadOnlyList<Callback> Rows { get; }
        public IReadOnlyDictionary<long, Host> Owners { get; }

        /// <summary>
        /// 回调的领域实例类型；不代表触发计划搜索分类。
        /// </summary>
        public enum HostKind { Buff, Continuous, Projectile, Area }

        /// <summary>
        /// 当前实例上尚有效的阶段回调槽位。
        /// </summary>
        public enum Stage { Interval, Remove, HitEffect, Hit, Tick, Arrival, Exit, Delay, Enter, Cross }

        /// <summary>
        /// 领域运行时身份，与配置号及来源角色分别保存。
        /// </summary>
        public readonly struct Host
        {
            internal Host(HostKind kind, string instanceId, int configId, int actorId, int sourceActorId, long sourceContextId, int createdFrame = -1)
            {
                Kind = kind;
                InstanceId = instanceId;
                ConfigId = configId;
                ActorId = actorId;
                SourceActorId = sourceActorId;
                SourceContextId = sourceContextId;
                CreatedFrame = createdFrame;
            }

            public HostKind Kind { get; }
            public string InstanceId { get; }
            public int ConfigId { get; }
            public int ActorId { get; }
            public int SourceActorId { get; }
            public long SourceContextId { get; }
            public int CreatedFrame { get; }
        }

        /// <summary>
        /// 单个槽位的计划引用及只读计时提示，不保证事件或执行条件会成立。
        /// </summary>
        public readonly struct Callback
        {
            internal Callback(in Host host, Stage stage, int slot, int triggerId, bool isPaused, int? nextFrame, float? remainingSeconds)
            {
                Owner = host;
                WaitingFor = stage;
                Slot = slot;
                TriggerId = triggerId;
                IsPaused = isPaused;
                NextFrame = nextFrame;
                RemainingSeconds = remainingSeconds;
            }

            public Host Owner { get; }
            public Stage WaitingFor { get; }
            public int Slot { get; }
            public int TriggerId { get; }
            public bool IsPaused { get; }
            public int? NextFrame { get; }
            public float? RemainingSeconds { get; }
        }
    }

    /// <summary>
    /// 沿用各模块的活动实例和阶段标记，在帧末投影诊断行。
    /// </summary>
    internal sealed class MobaBattleTriggerCallbackSampler
    {
        private readonly List<ProjectileStageState> _projectiles = new();
        private readonly List<AreaStageState> _areas = new();
        private readonly List<MobaBattleTriggerCallbackSnapshot.Callback> _rows = new();
        private readonly Dictionary<long, MobaBattleTriggerCallbackSnapshot.Host> _owners = new();

        internal MobaBattleTriggerCallbackSnapshot Sample(BattleDiagnosticSessionScope scope, int frame,
            MobaContinuousManager continuous, ProjectileService projectile, MobaAreaRuntimeService areas,
            MobaConfigDatabase configs, MobaProjectileLinkService links)
        {
            _rows.Clear();
            _owners.Clear();
            if (continuous != null) ReadContinuous(continuous, configs);
            var projectileAvailable = projectile != null && configs != null;
            var areaAvailable = projectileAvailable && areas != null;
            if (projectileAvailable)
            {
                projectile.CopyStageStates(_projectiles, _areas);
                ReadProjectiles(configs, links);
                if (areaAvailable) ReadAreas(configs, areas);
            }
            return new MobaBattleTriggerCallbackSnapshot(scope, frame, continuous != null, projectileAvailable, areaAvailable, _rows, _owners);
        }

        private void ReadContinuous(MobaContinuousManager manager, MobaConfigDatabase configs)
        {
            foreach (var instance in manager.GetAllContinuous())
            {
                if (instance == null || instance.IsTerminated || (!instance.IsActive && !instance.IsPaused) || instance.Config == null) continue;
                var buff = instance as BuffContinuousRuntime;
                if (buff == null && !(instance is MobaTriggerIntervalContinuousRuntime)) continue;
                var details = default(MobaContinuousRuntimeDebugInfo);
                (instance as IMobaContinuousRuntimeDebugSource)?.TryGetRuntimeDebugInfo(out details);
                var actorId = (instance.Config as IMobaContinuousProjectionConfig)?.OwnerActorId ?? details.TargetActorId;
                var host = new MobaBattleTriggerCallbackSnapshot.Host(buff != null ? MobaBattleTriggerCallbackSnapshot.HostKind.Buff :
                    MobaBattleTriggerCallbackSnapshot.HostKind.Continuous, instance.Config.Id, details.ConfigId,
                    actorId, details.SourceActorId, details.SourceContextId);
                var owner = manager.GetTriggerOwnerKey(instance);
                if (owner != 0) _owners[owner] = host;

                if (buff != null)
                {
                    if (buff.Runtime == null || configs == null || !configs.TryGetBuff(buff.BuffId, out var buffConfig) || buffConfig == null) continue;
                    Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Remove, buffConfig.OnRemoveEffects);
                }

                if (instance.Config is IMobaContinuousPeriodicConfig periodic && instance is IMobaContinuousIntervalState state &&
                    periodic.IntervalSeconds > 0 && !float.IsInfinity(periodic.IntervalSeconds))
                {
                    var remaining = state.IntervalRemainingSeconds;
                    Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Interval, periodic.IntervalEffectIds, instance.IsPaused,
                        remaining: float.IsNaN(remaining) || float.IsInfinity(remaining) ? (float?)null : Math.Max(0f, remaining));
                }
            }
        }

        private void ReadProjectiles(MobaConfigDatabase configs, MobaProjectileLinkService links)
        {
            foreach (var state in _projectiles)
            {
                if (!configs.TryGetProjectile(state.TemplateId, out var config) || config == null) continue;
                var source = default(ProjectileSourceContext);
                links?.TryGetSource(state.Id, out source);
                var host = new MobaBattleTriggerCallbackSnapshot.Host(MobaBattleTriggerCallbackSnapshot.HostKind.Projectile,
                    state.Id.Value.ToString(), state.TemplateId, state.OwnerActorId, source.SourceActorId, source.SourceContextId, state.SpawnFrame);
                if (config.OnHitEffectId > 0)
                    _rows.Add(new MobaBattleTriggerCallbackSnapshot.Callback(in host, MobaBattleTriggerCallbackSnapshot.Stage.HitEffect,
                        0, config.OnHitEffectId, state.IsSuspended, null, null));
                Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Hit, config.OnHitTriggerIds, state.IsSuspended);
                if (state.NextTickFrame.HasValue) Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Tick, config.OnTickTriggerIds, nextFrame: state.NextTickFrame);
                if (state.AwaitsArrival) Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Arrival, config.OnArrivalTriggerIds, state.IsSuspended);
                Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Exit, config.OnExitTriggerIds);
            }
        }

        private void ReadAreas(MobaConfigDatabase configs, MobaAreaRuntimeService areas)
        {
            foreach (var state in _areas)
            {
                if (!areas.TryGetArea(state.Id.Value, out var info) || !configs.TryGetAoe(info.TemplateId, out var config) || config == null) continue;
                var host = new MobaBattleTriggerCallbackSnapshot.Host(MobaBattleTriggerCallbackSnapshot.HostKind.Area,
                    info.AreaId.ToString(), info.TemplateId, info.OwnerActorId, info.OwnerActorId, info.SourceContextId, info.SpawnFrame);
                if (areas.HasPendingDelay(info.AreaId)) Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Delay, config.OnDelayTriggerIds, nextFrame: info.DelayTriggerFrame);
                if (!state.EnterConsumed)
                {
                    Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Enter, config.OnEnterTriggerIds);
                    if (state.BoundarySweep) Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Cross, config.OnCrossTriggerIds);
                }
                Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Exit, config.OnExitTriggerIds);
                if (state.NextStayFrame.HasValue) Add(in host, MobaBattleTriggerCallbackSnapshot.Stage.Tick, config.OnIntervalTriggerIds, nextFrame: state.NextStayFrame);
            }
        }

        private void Add(in MobaBattleTriggerCallbackSnapshot.Host host, MobaBattleTriggerCallbackSnapshot.Stage stage,
            IReadOnlyList<int> ids, bool paused = false, int? nextFrame = null, float? remaining = null)
        {
            if (ids == null) return;
            for (var index = 0; index < ids.Count; index++)
                if (ids[index] > 0) _rows.Add(new MobaBattleTriggerCallbackSnapshot.Callback(in host, stage, index, ids[index], paused, nextFrame, remaining));
        }
    }
}

using System;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Continuous;
using AbilityKit.Deterministic;

namespace AbilityKit.Demo.Moba.Services.Motion
{
    public sealed partial class MobaMotionContinuousRuntime
    {
        /// <summary>
        /// 表示受管运动的冻结配置、来源身份与进度；不持有原世界或来源对象。
        /// 网络适配与本地候选共用本领域的精确状态重建，不复制来源推进算法。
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

            internal long ElapsedRaw => _elapsedRaw;
            internal float DurationSeconds => _duration;

            internal StateSyncMotion(MobaMotionContinuousRuntime runtime, FixedDeltaMotionExactState motion,
                MobaMotionHitTriggerRuntime hit, bool collisionDash, bool hitClaimed)
                : this(new MobaMotionContinuousIdentity(runtime.Kind, runtime.ConfigId, runtime.SourceActorId,
                    runtime.TargetActorId, runtime.OwnerActorId, runtime.SourceContextId, runtime._source, runtime.BornFrame),
                    runtime.ModifierSourceId, motion, runtime._config.DurationSeconds.Value, runtime.ElapsedRaw,
                    hit, collisionDash, hitClaimed)
            {
            }

            private StateSyncMotion(MobaMotionContinuousIdentity identity, int modifierSourceId,
                FixedDeltaMotionExactState motion, float durationSeconds, long elapsedRaw,
                MobaMotionHitTriggerRuntime hit, bool collisionDash, bool hitClaimed)
            {
                Identity = identity;
                ModifierSourceId = modifierSourceId;
                Motion = motion;
                Hit = hit;
                _duration = durationSeconds;
                _elapsedRaw = elapsedRaw;
                _collisionDash = collisionDash;
                _hitClaimed = hitClaimed;
            }

            /// <summary>
            /// 从独立值读取有限、无回调的定量运动。这里只核验领域状态；
            /// Context 图、角色覆盖、来源次序及碰撞依赖仍由组合恢复单元预检。
            /// </summary>
            internal static StateSyncMotion ReadFixedDeltaValues(in MobaMotionContinuousIdentity identity,
                int modifierSourceId, in FixedDeltaMotionExactState motion, float durationSeconds, long elapsedRaw)
            {
                var value = new StateSyncMotion(identity, modifierSourceId, motion, durationSeconds, elapsedRaw,
                    default, false, false);
                value.ValidateFixedDeltaValues();
                return value;
            }

            /// <summary>
            /// 只读检查有限值资格；不创建 Continuous、触发回调或修改原来源。
            /// 用原 FixedDelta 精确状态验证拒绝损坏的冻结配置和计时。
            /// </summary>
            internal void ValidateFixedDeltaValues()
            {
                if (_collisionDash || _hitClaimed || Hit.IsValid || !Motion.Active ||
                    ModifierSourceId <= 0 || string.IsNullOrWhiteSpace(Identity.Kind) || Identity.ConfigId < 0 ||
                    Identity.SourceActorId <= 0 || Identity.TargetActorId <= 0 || Identity.OwnerActorId <= 0 ||
                    Identity.BornFrame < 0 || _elapsedRaw < 0 || !(_duration > 0f) || float.IsInfinity(_duration))
                    throw new InvalidOperationException("有限定量运动包含未覆盖的回调、身份或计时。");
                CreateFixedDelta();
            }

            private FixedDeltaMotionSource CreateFixedDelta()
            {
                var inner = new FixedDeltaMotionSource(Motion.Velocity, Fixed64.FromRaw(Motion.DurationRaw).ToSingle(),
                    Motion.Priority, Motion.GroupId, Motion.Stacking, Motion.CollisionPolicy, Motion.HasCollisionPolicy,
                    Motion.CompletionCollisionPolicy, Motion.HasCompletionCollisionPolicy);
                inner.RestoreExactState(in Motion);
                return inner;
            }

            /// <summary>
            /// 创建并静默绑定候选来源；注册顺序和仲裁顺序由截面拥有者统一安装。
            /// </summary>
            internal MobaMotionContinuousRuntime Rebuild(MobaActorRegistry actors, MotionPipeline pipeline)
            {
                if (!Motion.Active || _hitClaimed || (!_collisionDash && Hit.IsValid))
                    throw new InvalidOperationException("活动运动的终结状态无效。");
                var inner = CreateFixedDelta();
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
    }
}

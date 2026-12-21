using System;
using AbilityKit.Combat.MotionSystem.Constraints;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Core.Pooling;

namespace AbilityKit.Combat.MotionSystem.Generic
{
    /// <summary>
    /// 在给定时长内按恒定速率提供期望位移，支持普通碰撞覆盖和完成时碰撞覆盖。
    /// </summary>
    public sealed class FixedDeltaMotionSource : IMotionSource, IMotionFinishEventSource, IMotionSnapshotSource, IMotionCollisionPolicySource, IMotionCompletionCollisionPolicySource
    {
        private static readonly ObjectPool<FixedDeltaMotionSource> Pool = Pools.GetPool(
            createFunc: () => new FixedDeltaMotionSource(),
            onRelease: s => s.Reset(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private int _groupId;
        private MotionStacking _stacking;
        private int _priority;

        private Vec3 _deltaPerSecond;
        /*
         * 每步直接扣减 Q32.32 定点原始值，只在对外读取剩余时间时转换成浮点秒数。
         */
        private long _timeLeftRaw;
        private long _durationRaw;
        private bool _active;

        private MotionCollisionConstraints _collisionPolicy;
        private bool _hasCollisionPolicy;
        private MotionCollisionConstraints _completionCollisionPolicy;
        private bool _hasCompletionCollisionPolicy;

        private FixedDeltaMotionSource()
        {
            Reset();
        }

        /// <summary>
        /// 创建一个不经过池租借的恒速来源，初始剩余时间等于指定时长。
        /// </summary>
        public FixedDeltaMotionSource(
            in Vec3 deltaPerSecond,
            float duration,
            int priority,
            int groupId,
            MotionStacking stacking,
            MotionCollisionConstraints collisionPolicy = default,
            bool hasCollisionPolicy = false,
            MotionCollisionConstraints completionCollisionPolicy = default,
            bool hasCompletionCollisionPolicy = false)
        {
            Configure(
                in deltaPerSecond,
                duration,
                priority,
                groupId,
                stacking,
                collisionPolicy,
                hasCollisionPolicy,
                completionCollisionPolicy,
                hasCompletionCollisionPolicy);
        }

        /// <summary>
        /// 从池取得恒速来源，完整覆盖速度、时长、仲裁参数和两类碰撞策略。
        /// </summary>
        public static FixedDeltaMotionSource Rent(
            in Vec3 deltaPerSecond,
            float duration,
            int priority,
            int groupId,
            MotionStacking stacking,
            MotionCollisionConstraints collisionPolicy = default,
            bool hasCollisionPolicy = false,
            MotionCollisionConstraints completionCollisionPolicy = default,
            bool hasCompletionCollisionPolicy = false)
        {
            var source = Pool.Get();
            source.Configure(
                in deltaPerSecond,
                duration,
                priority,
                groupId,
                stacking,
                collisionPolicy,
                hasCollisionPolicy,
                completionCollisionPolicy,
                hasCompletionCollisionPolicy);
            return source;
        }

        /// <summary>
        /// 归还并重置来源；空引用无操作。调用者应先将来源从运动管线解绑，归还后不得继续使用。
        /// </summary>
        public static void Release(FixedDeltaMotionSource source)
        {
            if (source == null) return;
            Pool.Release(source);
        }

        /// <summary>
        /// 重新设定恒速移动及碰撞策略，并按时长重启计时。
        /// </summary>
        /// <param name="deltaPerSecond">世界空间中每秒请求的位移，不是本帧增量。</param>
        /// <param name="duration">总时长（秒）；非正值不会激活来源。</param>
        /// <param name="priority">同组独占仲裁使用的优先级。</param>
        /// <param name="groupId">该来源参与仲裁的组标识。</param>
        /// <param name="stacking">该来源采用的位移叠加方式。</param>
        /// <param name="collisionPolicy">来源活动时可参与仲裁的碰撞覆盖策略。</param>
        /// <param name="hasCollisionPolicy">是否配置活动期覆盖。</param>
        /// <param name="completionCollisionPolicy">来源结束时可参与仲裁的碰撞覆盖策略。</param>
        /// <param name="hasCompletionCollisionPolicy">是否配置结束时覆盖。</param>
        public void Configure(
            in Vec3 deltaPerSecond,
            float duration,
            int priority,
            int groupId,
            MotionStacking stacking,
            MotionCollisionConstraints collisionPolicy = default,
            bool hasCollisionPolicy = false,
            MotionCollisionConstraints completionCollisionPolicy = default,
            bool hasCompletionCollisionPolicy = false)
        {
            _deltaPerSecond = deltaPerSecond;
            _timeLeftRaw = DeterministicMathBridge.ToFixed(duration).RawValue;
            _durationRaw = _timeLeftRaw;
            _priority = priority;
            _groupId = groupId;
            _stacking = stacking;
            _active = duration > 0f;
            _collisionPolicy = collisionPolicy;
            _hasCollisionPolicy = hasCollisionPolicy;
            _completionCollisionPolicy = completionCollisionPolicy;
            _hasCompletionCollisionPolicy = hasCompletionCollisionPolicy;
        }

        /// <summary>
        /// 清除位移、时长与碰撞配置，恢复默认仲裁参数并停用来源；不派发通知。
        /// </summary>
        public void Reset()
        {
            _groupId = MotionGroups.Ability;
            _stacking = MotionStacking.ExclusiveHighestPriority;
            _priority = 0;
            _deltaPerSecond = Vec3.Zero;
            _timeLeftRaw = 0L;
            _durationRaw = 0L;
            _active = false;
            _collisionPolicy = default;
            _hasCollisionPolicy = false;
            _completionCollisionPolicy = default;
            _hasCompletionCollisionPolicy = false;
        }

        /// <summary>
        /// 返回参与运动仲裁的来源组标识。
        /// </summary>
        public int GroupId => _groupId;
        /// <summary>
        /// 返回当前位移叠加方式。
        /// </summary>
        public MotionStacking Stacking => _stacking;
        /// <summary>
        /// 指定管线在该来源结束时使用到期通知，而不是轨迹到达通知。
        /// </summary>
        public MotionFinishEvent FinishEvent => MotionFinishEvent.Expired;
        /// <summary>
        /// 返回同组独占仲裁使用的优先级。
        /// </summary>
        public int Priority => _priority;
        /// <summary>
        /// 指示该来源当前是否仍活动，可由推进耗尽或取消转为非活动。
        /// </summary>
        public bool IsActive => _active;

        /// <summary>
        /// 以浮点秒数读取剩余时长；精确恢复不使用此转换结果。
        /// </summary>
        public float TimeLeft => Deterministic.Fixed64.FromRaw(_timeLeftRaw).ToSingle();

        /// <summary>
        /// 指示来源活动时是否提供碰撞覆盖策略。
        /// </summary>
        public bool HasCollisionPolicy => _hasCollisionPolicy;
        /// <summary>
        /// 返回活动期碰撞覆盖的配置；仅在覆盖启用并通过管线仲裁时生效。
        /// </summary>
        public MotionCollisionConstraints CollisionPolicy => _collisionPolicy;
        /// <summary>
        /// 指示来源结束时是否提供碰撞覆盖策略。
        /// </summary>
        public bool HasCompletionCollisionPolicy => _hasCompletionCollisionPolicy;
        /// <summary>
        /// 返回结束时的碰撞覆盖配置；在管线对本帧位移求解时仍需参与仲裁。
        /// </summary>
        public MotionCollisionConstraints CompletionCollisionPolicy => _completionCollisionPolicy;

        /// <summary>
        /// 捕获定点时长、活动标记和冻结配置，以便校验并恢复同一来源。
        /// </summary>
        public FixedDeltaMotionExactState CaptureExactState() => new FixedDeltaMotionExactState(
            _durationRaw, _timeLeftRaw, _active, _deltaPerSecond, _groupId, _priority, _stacking,
            _hasCollisionPolicy, _collisionPolicy, _hasCompletionCollisionPolicy, _completionCollisionPolicy);

        /// <summary>
        /// 校验精确快照的计时范围、活动标记及冻结配置是否与当前来源匹配。
        /// </summary>
        /// <exception cref="InvalidOperationException">精确状态无效，或其冻结配置与当前来源不同。</exception>
        public void ValidateExactState(in FixedDeltaMotionExactState state)
        {
            if (state.DurationRaw < 0 || state.TimeLeftRaw < 0 || state.TimeLeftRaw > state.DurationRaw ||
                state.Active != (state.TimeLeftRaw > 0) ||
                !Finite(state.Velocity.X) || !Finite(state.Velocity.Y) || !Finite(state.Velocity.Z) ||
                !Enum.IsDefined(typeof(MotionStacking), state.Stacking) ||
                state.DurationRaw != _durationRaw || state.GroupId != _groupId || state.Priority != _priority ||
                state.Stacking != _stacking || !state.Velocity.Equals(_deltaPerSecond) ||
                state.HasCollisionPolicy != _hasCollisionPolicy || !state.CollisionPolicy.Equals(_collisionPolicy) ||
                state.HasCompletionCollisionPolicy != _hasCompletionCollisionPolicy ||
                !state.CompletionCollisionPolicy.Equals(_completionCollisionPolicy))
                throw new InvalidOperationException("Invalid FixedDelta exact state or changed frozen source configuration.");
        }

        /// <summary>
        /// 验证冻结配置后，在原来源上恢复精确剩余时间与活动标记，不触发生命周期回调。
        /// </summary>
        public void RestoreExactState(in FixedDeltaMotionExactState state)
        {
            ValidateExactState(in state);
            _timeLeftRaw = state.TimeLeftRaw;
            _active = state.Active;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>
        /// 用不超过剩余时长的正时间步累加期望位移，并在剩余时间进入定点容差时停用。
        /// </summary>
        /// <remarks>不修改实体位置；管线决定是否以及如何应用该位移。</remarks>
        public void Tick(int id, ref MotionState state, float dt, ref Vec3 outDesiredDelta)
        {
            if (!_active) return;
            if (dt <= 0f) return;

            var epsilonRaw = DeterministicMathBridge.Epsilon.RawValue;
            if (_timeLeftRaw <= epsilonRaw)
            {
                _timeLeftRaw = 0L;
                _active = false;
                return;
            }

            var dtRaw = DeterministicMathBridge.ToFixed(dt).RawValue;
            var stepRaw = dtRaw < _timeLeftRaw ? dtRaw : _timeLeftRaw;
            _timeLeftRaw -= stepRaw;

            outDesiredDelta = outDesiredDelta + _deltaPerSecond * Deterministic.Fixed64.FromRaw(stepRaw).ToSingle();

            if (_timeLeftRaw <= epsilonRaw)
            {
                _timeLeftRaw = 0L;
                _active = false;
            }
        }

        /// <summary>
        /// 清空剩余时长并停用来源，保留原配置；本方法不直接派发通知。
        /// </summary>
        public void Cancel()
        {
            _timeLeftRaw = 0L;
            _active = false;
        }

        /// <summary>
        /// 导出轻量运动快照；剩余时间转换为浮点秒数，不包含总时长和碰撞策略。
        /// </summary>
        public bool ExportSnapshot(out MotionSourceSnapshot snapshot)
        {
            snapshot = new MotionSourceSnapshot
            {
                GroupId = _groupId,
                Priority = _priority,
                Stacking = _stacking,
                IsActive = _active,
                TimeLeft = TimeLeft,
                Vector0 = _deltaPerSecond,
            };
            return true;
        }

        /// <summary>
        /// 导入轻量快照的仲裁、速度、活动标记与剩余时长，不校验冻结配置或恢复总时长与碰撞策略。
        /// </summary>
        public bool ImportSnapshot(in MotionSourceSnapshot snapshot)
        {
            _groupId = snapshot.GroupId;
            _priority = snapshot.Priority;
            _stacking = snapshot.Stacking;
            _active = snapshot.IsActive;
            _timeLeftRaw = DeterministicMathBridge.ToFixed(snapshot.TimeLeft).RawValue;
            _deltaPerSecond = snapshot.Vector0;
            return true;
        }
    }

    /// <summary>
    /// 同一运动来源的精确值状态；与轻量运动快照不同，计时以定点原始值保存，不经过浮点往返。
    /// </summary>
    public readonly struct FixedDeltaMotionExactState
    {
        /// <summary>
        /// 按原值记录计时和冻结配置；构造时不校验，恢复前由来源校验。
        /// </summary>
        public FixedDeltaMotionExactState(long durationRaw, long timeLeftRaw, bool active, Vec3 velocity, int groupId,
            int priority, MotionStacking stacking, bool hasCollisionPolicy, MotionCollisionConstraints collisionPolicy,
            bool hasCompletionCollisionPolicy, MotionCollisionConstraints completionCollisionPolicy)
        {
            DurationRaw = durationRaw; TimeLeftRaw = timeLeftRaw; Active = active; Velocity = velocity; GroupId = groupId;
            Priority = priority; Stacking = stacking; HasCollisionPolicy = hasCollisionPolicy;
            CollisionPolicy = collisionPolicy; HasCompletionCollisionPolicy = hasCompletionCollisionPolicy;
            CompletionCollisionPolicy = completionCollisionPolicy;
        }
        /// <summary>
        /// Q32.32 定点总时长的原始值，语义单位为秒。
        /// </summary>
        public long DurationRaw { get; }
        /// <summary>
        /// Q32.32 定点剩余时长的原始值，避免经过浮点秒数往返。
        /// </summary>
        public long TimeLeftRaw { get; }
        /// <summary>
        /// 捕获时的活动标记；有效精确状态中应与剩余时间是否为正相符。
        /// </summary>
        public bool Active { get; }
        /// <summary>
        /// 世界空间每秒请求的位移，用于对照冻结配置。
        /// </summary>
        public Vec3 Velocity { get; }
        /// <summary>
        /// 捕获时的运动组标识，用于校验原来源配置。
        /// </summary>
        public int GroupId { get; }
        /// <summary>
        /// 捕获时的仲裁优先级，用于校验原来源配置。
        /// </summary>
        public int Priority { get; }
        /// <summary>
        /// 捕获时的叠加方式，用于校验原来源配置。
        /// </summary>
        public MotionStacking Stacking { get; }
        /// <summary>
        /// 捕获时是否启用了活动期碰撞覆盖。
        /// </summary>
        public bool HasCollisionPolicy { get; }
        /// <summary>
        /// 捕获时的活动期碰撞覆盖配置。
        /// </summary>
        public MotionCollisionConstraints CollisionPolicy { get; }
        /// <summary>
        /// 捕获时是否启用了结束时碰撞覆盖。
        /// </summary>
        public bool HasCompletionCollisionPolicy { get; }
        /// <summary>
        /// 捕获时的结束碰撞覆盖配置。
        /// </summary>
        public MotionCollisionConstraints CompletionCollisionPolicy { get; }
    }
}

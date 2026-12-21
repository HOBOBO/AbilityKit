using AbilityKit.Combat.MotionSystem.Constraints;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Core.Pooling;

namespace AbilityKit.Combat.MotionSystem.Trajectory
{
    /// <summary>
    /// 将相邻轨迹采样点之间的差量加入本帧期望位移，位置提交和碰撞由运动管线负责。
    /// </summary>
    public sealed class TrajectoryMotionSource : IMotionSource, IMotionFinishEventSource, IMotionSnapshotSource, IMotionCollisionPolicySource
    {
        private static readonly ObjectPool<TrajectoryMotionSource> Pool = Pools.GetPool(
            createFunc: () => new TrajectoryMotionSource(),
            onRelease: s => s.Reset(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private ITrajectory3D _trajectory;
        private int _priority;
        private int _groupId;
        private MotionStacking _stacking;
        /*
         * 时间累计使用 Q32.32 定点原始值；采样入口只接受浮点秒数，在读取采样时间时换算。
         */
        private long _timeRaw;
        private long _durationRaw;
        private bool _active;
        private MotionCollisionConstraints _collisionPolicy;
        private bool _hasCollisionPolicy;

        private TrajectoryMotionSource()
        {
            Reset();
        }

        /// <summary>
        /// 创建一个不经过池租借的轨迹来源，按给定分组、优先级和碰撞策略从零开始计时。
        /// </summary>
        public TrajectoryMotionSource(
            ITrajectory3D trajectory,
            int priority = 10,
            int groupId = MotionGroups.Ability,
            MotionStacking stacking = MotionStacking.ExclusiveHighestPriority,
            MotionCollisionConstraints collisionPolicy = default,
            bool hasCollisionPolicy = false)
        {
            Configure(trajectory, priority, groupId, stacking, collisionPolicy, hasCollisionPolicy);
        }

        /// <summary>
        /// 从池取得一个已按参数重新配置的轨迹来源；不再使用时由租用方归还。
        /// </summary>
        public static TrajectoryMotionSource Rent(
            ITrajectory3D trajectory,
            int priority = 10,
            int groupId = MotionGroups.Ability,
            MotionStacking stacking = MotionStacking.ExclusiveHighestPriority,
            MotionCollisionConstraints collisionPolicy = default,
            bool hasCollisionPolicy = false)
        {
            var source = Pool.Get();
            source.Configure(trajectory, priority, groupId, stacking, collisionPolicy, hasCollisionPolicy);
            return source;
        }

        /// <summary>
        /// 归还来源并清除轨迹引用；空引用无操作，归还后不得继续使用该实例。
        /// </summary>
        public static void Release(TrajectoryMotionSource source)
        {
            if (source == null) return;
            Pool.Release(source);
        }

        /// <summary>
        /// 绑定轨迹并把采样时间重置为零；仅非空且时长为正的轨迹会被激活。
        /// </summary>
        /// <param name="trajectory">供每帧采样的轨迹实例。</param>
        /// <param name="priority">同组独占仲裁使用的优先级。</param>
        /// <param name="groupId">该来源参与仲裁的组标识。</param>
        /// <param name="stacking">该来源采用的位移叠加方式。</param>
        /// <param name="collisionPolicy">供管线选择的碰撞覆盖策略。</param>
        /// <param name="hasCollisionPolicy">是否启用所给的碰撞覆盖策略。</param>
        public void Configure(
            ITrajectory3D trajectory,
            int priority = 10,
            int groupId = MotionGroups.Ability,
            MotionStacking stacking = MotionStacking.ExclusiveHighestPriority,
            MotionCollisionConstraints collisionPolicy = default,
            bool hasCollisionPolicy = false)
        {
            _trajectory = trajectory;
            _priority = priority;
            _groupId = groupId;
            _stacking = stacking;
            _timeRaw = 0L;
            _durationRaw = trajectory != null
                ? DeterministicMathBridge.ToFixed(trajectory.Duration).RawValue
                : 0L;
            _active = trajectory != null && trajectory.Duration > 0f;
            _collisionPolicy = collisionPolicy;
            _hasCollisionPolicy = hasCollisionPolicy;
        }

        /// <summary>
        /// 清除轨迹、时间和碰撞覆盖并恢复默认仲裁配置；不派发通知。
        /// </summary>
        public void Reset()
        {
            _trajectory = null;
            _priority = 10;
            _groupId = MotionGroups.Ability;
            _stacking = MotionStacking.ExclusiveHighestPriority;
            _timeRaw = 0L;
            _durationRaw = 0L;
            _active = false;
            _collisionPolicy = default;
            _hasCollisionPolicy = false;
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
        /// 指定管线在该来源结束时使用到达通知；不代表实际位置已达到轨迹终点。
        /// </summary>
        public MotionFinishEvent FinishEvent => MotionFinishEvent.Arrive;

        /// <summary>
        /// 返回同组独占仲裁使用的优先级。
        /// </summary>
        public int Priority => _priority;
        /// <summary>
        /// 指示来源是否仍可随正时间步推进。
        /// </summary>
        public bool IsActive => _active;
        /// <summary>
        /// 指示碰撞策略能否参与管线的覆盖仲裁。
        /// </summary>
        public bool HasCollisionPolicy => _hasCollisionPolicy;
        /// <summary>
        /// 返回配置的碰撞策略；是否有效由启用标记和管线仲裁决定。
        /// </summary>
        public MotionCollisionConstraints CollisionPolicy => _collisionPolicy;

        /// <summary>
        /// 返回以秒表示的当前采样时间；内部累计采用定点数。
        /// </summary>
        public float Time => Deterministic.Fixed64.FromRaw(_timeRaw).ToSingle();

        /// <summary>
        /// 指示来源是否已停用、未绑定轨迹或采样时间已达到末端；取消也视为结束。
        /// </summary>
        public bool IsFinished
        {
            get
            {
                if (!_active || _trajectory == null) return true;
                return _timeRaw >= _durationRaw;
            }
        }

        /// <summary>
        /// 对正时间步采样前后两个位置，追加其差量，有朝向样本时更新运动朝向。
        /// </summary>
        /// <remarks>采样时间最多推进到轨迹末端，届时停用来源；本方法不直接提交位置。</remarks>
        public void Tick(int id, ref MotionState state, float dt, ref Vec3 outDesiredDelta)
        {
            if (!_active || _trajectory == null) return;
            if (dt <= 0f) return;

            var prev = _trajectory.SamplePosition(Time);
            _timeRaw += DeterministicMathBridge.ToFixed(dt).RawValue;
            if (_timeRaw > _durationRaw) _timeRaw = _durationRaw;
            var next = _trajectory.SamplePosition(Time);

            outDesiredDelta = outDesiredDelta + (next - prev);

            if (_trajectory.TrySampleForward(Time, out var f))
            {
                state.Forward = f;
            }

            if (_timeRaw >= _durationRaw)
            {
                _active = false;
            }
        }

        /// <summary>
        /// 停用当前来源，保留轨迹及已累计的时间；本方法不直接派发结束通知。
        /// </summary>
        public void Cancel()
        {
            _active = false;
        }

        /// <summary>
        /// 导出仲裁信息、活动状态及浮点秒数；不包含轨迹对象或碰撞策略。
        /// </summary>
        public bool ExportSnapshot(out MotionSourceSnapshot snapshot)
        {
            snapshot = new MotionSourceSnapshot
            {
                GroupId = _groupId,
                Priority = _priority,
                Stacking = _stacking,
                IsActive = _active,
                Time = Time,
            };
            return true;
        }

        /// <summary>
        /// 将仲裁信息与时间导入已有来源，时间钳制到已有轨迹的有效范围。
        /// </summary>
        /// <returns>存在已绑定轨迹时返回真；返回假时也可能已写入部分字段。</returns>
        public bool ImportSnapshot(in MotionSourceSnapshot snapshot)
        {
            _groupId = snapshot.GroupId;
            _priority = snapshot.Priority;
            _stacking = snapshot.Stacking;
            _active = snapshot.IsActive && _trajectory != null;
            _timeRaw = DeterministicMathBridge.ToFixed(snapshot.Time).RawValue;
            if (_trajectory != null)
            {
                _durationRaw = DeterministicMathBridge.ToFixed(_trajectory.Duration).RawValue;
                if (_timeRaw > _durationRaw) _timeRaw = _durationRaw;
            }
            if (_timeRaw < 0L) _timeRaw = 0L;
            return _trajectory != null;
        }
    }
}

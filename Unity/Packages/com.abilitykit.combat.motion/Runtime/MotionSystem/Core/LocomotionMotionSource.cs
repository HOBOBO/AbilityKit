using AbilityKit.Core.Mathematics;
using AbilityKit.Core.Pooling;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 指定基础移动的平面输入是世界坐标方向还是相对当前朝向的方向。
    /// </summary>
    public enum MotionInputSpace
    {
        /// <summary>
        /// 直接使用输入的世界横向和平面纵向分量。
        /// </summary>
        World = 0,
        /// <summary>
        /// 根据当前朝向将输入分解为向右和向前的平面分量。
        /// </summary>
        Local = 1,
    }

    /// <summary>
    /// 将持续平面输入换算为可叠加的基础位移；无输入时来源仍保持活动。
    /// </summary>
    public sealed class LocomotionMotionSource : IMotionSource, IMotionSnapshotSource
    {
        private static readonly ObjectPool<LocomotionMotionSource> Pool = Pools.GetPool(
            createFunc: () => new LocomotionMotionSource(),
            onRelease: s => s.Reset(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private Vec3 _input;
        private float _speed;
        private MotionInputSpace _space;
        private int _priority;

        private LocomotionMotionSource()
        {
            Reset();
        }

        /// <summary>
        /// 创建独立来源并设置移动参数，初始输入为零。
        /// </summary>
        public LocomotionMotionSource(float speed, MotionInputSpace space = MotionInputSpace.Local, int priority = 0)
        {
            Configure(speed, space, priority);
        }

        /// <summary>
        /// 从池中租用来源并重新设置移动参数、清空输入；使用结束后由持有者归还。
        /// </summary>
        public static LocomotionMotionSource Rent(float speed, MotionInputSpace space = MotionInputSpace.Local, int priority = 0)
        {
            var source = Pool.Get();
            source.Configure(speed, space, priority);
            return source;
        }

        /// <summary>
        /// 归还来源并重置其配置和输入；空引用忽略。
        /// 调用方须先解除管线及其他持有者的引用，避免重复归还或归还后继续使用。
        /// </summary>
        public static void Release(LocomotionMotionSource source)
        {
            if (source == null) return;
            Pool.Release(source);
        }

        /// <summary>
        /// 设置速度、输入空间和优先级，并清除此前输入；不会调整管线中现有的排序。
        /// </summary>
        public void Configure(float speed, MotionInputSpace space = MotionInputSpace.Local, int priority = 0)
        {
            _speed = speed;
            _space = space;
            _priority = priority;
            _input = Vec3.Zero;
        }

        /// <summary>
        /// 清空输入，将速度和优先级置零，并恢复本地输入空间。
        /// </summary>
        public void Reset()
        {
            _input = Vec3.Zero;
            _speed = 0f;
            _space = MotionInputSpace.Local;
            _priority = 0;
        }

        /// <summary>
        /// 固定使用基础移动组。
        /// </summary>
        public int GroupId => MotionGroups.Locomotion;

        /// <summary>
        /// 固定采用叠加方式，仍可能受管线组间抑制规则影响。
        /// </summary>
        public MotionStacking Stacking => MotionStacking.Additive;

        /// <summary>
        /// 当前配置的来源优先级。
        /// </summary>
        public int Priority => _priority;

        /// <summary>
        /// 基础移动来源始终保持活动，空输入或取消不会令其自动出栈。
        /// </summary>
        public bool IsActive => true;

        /// <summary>
        /// 移动速度，按每秒位移单位计算；非正速度不产生贡献。
        /// </summary>
        public float Speed
        {
            get => _speed;
            set => _speed = value;
        }

        /// <summary>
        /// 选择按世界方向解释输入，或相对当前朝向解释输入。
        /// </summary>
        public MotionInputSpace Space
        {
            get => _space;
            set => _space = value;
        }

        /// <summary>
        /// 当前未归一化的输入向量，平面分量由输入设置方法写入。
        /// </summary>
        public Vec3 Input => _input;

        /// <summary>
        /// 设置平面输入，竖直分量固定为零；此处不做归一化。
        /// </summary>
        public void SetInput(float x, float z)
        {
            _input = new Vec3(x, 0f, z);
        }

        /// <summary>
        /// 将有效输入转换为平面方向并归一化，再把方向乘速度和秒数累加到期望位移。
        /// 非正速度、非正步长和近零输入不贡献位移；本地朝向退化时使用世界正 Z 方向。
        /// </summary>
        public void Tick(int id, ref MotionState state, float dt, ref Vec3 outDesiredDelta)
        {
            if (dt <= 0f) return;
            if (_speed <= 0f) return;
            if (_input.SqrMagnitude <= 0.0000001f) return;

            Vec3 dir;
            if (_space == MotionInputSpace.World)
            {
                dir = _input;
            }
            else
            {
                var f = state.Forward;
                f = new Vec3(f.X, 0f, f.Z);
                var fMag = DeterministicMathBridge.Magnitude(in f);
                if (fMag <= 0.00001f)
                {
                    f = new Vec3(0f, 0f, 1f);
                }
                else
                {
                    f = f / fMag;
                }

                var r = new Vec3(f.Z, 0f, -f.X);
                dir = r * _input.X + f * _input.Z;
            }

            var mag = DeterministicMathBridge.Magnitude(in dir);
            if (mag <= 0.00001f) return;
            dir = dir / mag;

            outDesiredDelta = outDesiredDelta + dir * (_speed * dt);
        }

        /// <summary>
        /// 清空当前输入，不改变配置或活动状态。
        /// </summary>
        public void Cancel()
        {
            _input = Vec3.Zero;
        }

        /// <summary>
        /// 导出输入、速度、空间和优先级，以及固定的分组、叠加方式和活动标记；始终返回真。
        /// </summary>
        public bool ExportSnapshot(out MotionSourceSnapshot snapshot)
        {
            snapshot = new MotionSourceSnapshot
            {
                GroupId = GroupId,
                Priority = _priority,
                Stacking = Stacking,
                IsActive = true,
                Vector0 = _input,
                Float0 = _speed,
                Index = (int)_space,
            };
            return true;
        }

        /// <summary>
        /// 从已有快照写回输入、速度、空间与优先级；不验证分组、活动标记或空间枚举，也不重排管线。
        /// </summary>
        public bool ImportSnapshot(in MotionSourceSnapshot snapshot)
        {
            _priority = snapshot.Priority;
            _input = snapshot.Vector0;
            _speed = snapshot.Float0;
            _space = (MotionInputSpace)snapshot.Index;
            return true;
        }
    }
}

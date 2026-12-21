using System;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Core.Pooling;

namespace AbilityKit.Combat.MotionSystem.Generic
{
    /// <summary>
    /// 包装另一个运动来源，缩放它写出的位移，不缩放其时间步或对运动状态的直接修改。
    /// </summary>
    public sealed class ScaledMotionSource : IMotionSource, IMotionSnapshotSource
    {
        private static readonly ObjectPool<ScaledMotionSource> Pool = Pools.GetPool(
            createFunc: () => new ScaledMotionSource(),
            onRelease: s => s.Reset(),
            defaultCapacity: 64,
            maxSize: 2048,
            collectionCheck: false);

        private IMotionSource _inner;
        private float _scale;
        private int _groupId;
        private MotionStacking _stacking;
        private int _priority;

        private ScaledMotionSource()
        {
            Reset();
        }

        /// <summary>
        /// 创建一个不经过池租借的包装来源；内层来源须非空。
        /// </summary>
        public ScaledMotionSource(IMotionSource inner, float scale, int groupId = 0, MotionStacking stacking = MotionStacking.Additive, int priority = int.MinValue)
        {
            Configure(inner, scale, groupId, stacking, priority);
        }

        /// <summary>
        /// 从池取得包装来源并设定内层、倍率与仲裁配置；不租借内层实例。
        /// </summary>
        public static ScaledMotionSource Rent(IMotionSource inner, float scale, int groupId = 0, MotionStacking stacking = MotionStacking.Additive, int priority = int.MinValue)
        {
            var source = Pool.Get();
            source.Configure(inner, scale, groupId, stacking, priority);
            return source;
        }

        /// <summary>
        /// 归还并重置包装来源；空引用无操作，不归还或取消内层来源。
        /// </summary>
        public static void Release(ScaledMotionSource source)
        {
            if (source == null) return;
            Pool.Release(source);
        }

        /// <summary>
        /// 设置内层来源和位移倍率；内层为空时拒绝配置。
        /// </summary>
        /// <param name="inner">要包装的非空运动来源。</param>
        /// <param name="scale">位移倍率；零会暂停调用内层的推进方法。</param>
        /// <param name="groupId">组标识；零表示取配置时内层的组标识。</param>
        /// <param name="stacking">包装来源的叠加方式，不沿用内层设置。</param>
        /// <param name="priority">仲裁优先级；最小整数表示取配置时内层的优先级。</param>
        public void Configure(IMotionSource inner, float scale, int groupId = 0, MotionStacking stacking = MotionStacking.Additive, int priority = int.MinValue)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _scale = scale;
            _groupId = groupId != 0 ? groupId : inner.GroupId;
            _stacking = stacking;
            _priority = priority != int.MinValue ? priority : inner.Priority;
        }

        /// <summary>
        /// 解除对内层的引用并恢复默认包装配置，不修改或取消内层。
        /// </summary>
        public void Reset()
        {
            _inner = null;
            _scale = 1f;
            _groupId = 0;
            _stacking = MotionStacking.Additive;
            _priority = 0;
        }

        /// <summary>
        /// 返回包装来源当前的组标识，不随内层后续变更自动更新。
        /// </summary>
        public int GroupId => _groupId;

        /// <summary>
        /// 返回包装来源的叠加方式。
        /// </summary>
        public MotionStacking Stacking => _stacking;

        /// <summary>
        /// 返回包装来源当前的优先级，不随内层后续变更自动更新。
        /// </summary>
        public int Priority => _priority;

        /// <summary>
        /// 在且仅在内层已绑定且仍活动时为真；倍率为零不改变活动标记。
        /// </summary>
        public bool IsActive => _inner != null && _inner.IsActive;

        /// <summary>
        /// 获取或设置写出位移的倍率；零暂停内层推进，负值反转其位移。
        /// </summary>
        public float Scale
        {
            get => _scale;
            set => _scale = value;
        }

        /// <summary>
        /// 用原时间步推进内层，缩放其增量后累加；倍率为零或未绑定时不调用内层。
        /// </summary>
        public void Tick(int id, ref MotionState state, float dt, ref Vec3 outDesiredDelta)
        {
            if (_inner == null) return;
            if (_scale == 0f) return;

            var tmp = Vec3.Zero;
            _inner.Tick(id, ref state, dt, ref tmp);
            outDesiredDelta = outDesiredDelta + tmp * _scale;
        }

        /// <summary>
        /// 将取消请求转给已绑定的内层，不解除绑定。
        /// </summary>
        public void Cancel()
        {
            _inner?.Cancel();
        }

        /// <summary>
        /// 导出包装的仲裁信息、倍率与当前活动标记，不导出内层的运行状态。
        /// </summary>
        public bool ExportSnapshot(out MotionSourceSnapshot snapshot)
        {
            snapshot = new MotionSourceSnapshot
            {
                GroupId = _groupId,
                Priority = _priority,
                Stacking = _stacking,
                IsActive = IsActive,
                Float0 = _scale,
            };
            return true;
        }

        /// <summary>
        /// 导入包装的仲裁信息及倍率，不导入活动标记或恢复内层。
        /// </summary>
        /// <returns>内层已经绑定时返回真；返回假也会写入包装字段。</returns>
        public bool ImportSnapshot(in MotionSourceSnapshot snapshot)
        {
            _groupId = snapshot.GroupId;
            _priority = snapshot.Priority;
            _stacking = snapshot.Stacking;
            _scale = snapshot.Float0;
            return _inner != null;
        }
    }
}

using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Builder.Components;
using AbilityKit.Ability.Host.Framework;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 将世界快照服务适配成宿主级读取功能；保留底层取值语义，不生成或缓存快照。
    /// </summary>
    public sealed class SimpleSnapshotProvider : ISnapshotProvider
    {
        private readonly IWorldStateSnapshotProvider _inner;

        /// <summary>
        /// 绑定非空世界快照提供器，不接管其初始化和释放责任。
        /// </summary>
        public SimpleSnapshotProvider(IWorldStateSnapshotProvider inner)
        {
            _inner = inner ?? throw new System.ArgumentNullException(nameof(inner));
        }

        /// <summary>
        /// 委托底层提供器按指定帧取快照，保留其结果、异常和负载引用约定。
        /// </summary>
        public bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot)
        {
            if (_inner != null)
            {
                return _inner.TryGetSnapshot(frame, out snapshot);
            }

            snapshot = default;
            return false;
        }

        /// <summary>
        /// 以宿主快照接口为键登记当前适配器；空注册表不操作，不向世界容器注册。
        /// </summary>
        public void Register(IHostRuntimeFeatures features)
        {
            if (features != null)
            {
                features.RegisterFeature<ISnapshotProvider>(this);
            }
        }
    }
}

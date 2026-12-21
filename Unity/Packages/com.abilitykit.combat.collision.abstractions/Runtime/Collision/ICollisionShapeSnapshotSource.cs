using System;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 碰撞体的完整构造值；保留原身份和局部形状，避免重复变换造成舍入漂移。
    /// 不包含 Actor 生命周期、层关系或查询工作区。
    /// </summary>
    public readonly struct CollisionShapeState
    {
        /// <summary>
        /// 原世界内的稳定碰撞体身份。
        /// </summary>
        public readonly ColliderId Id;
        /// <summary>
        /// 完整世界变换。
        /// </summary>
        public readonly Transform3 Transform;
        /// <summary>
        /// 未经过世界变换的形状。
        /// </summary>
        public readonly ColliderShape Shape;
        /// <summary>
        /// 原碰撞层。
        /// </summary>
        public readonly int LayerId;

        /// <summary>
        /// 保存独立纯值，不持有可变运行时对象。
        /// </summary>
        public CollisionShapeState(ColliderId id, in Transform3 transform, in ColliderShape shape, int layerId)
        { Id = id; Transform = transform; Shape = shape; LayerId = layerId; }
    }

    /// <summary>
    /// 可选的只读完整形状截面；宿主在世界线程调用，调用期间不得修改世界。
    /// 按碰撞体身份递增追加全部匹配形状；修订包含增删、变换、形状和层的变化，
    /// 包括两次读取之间改回原值的变化。零掩码沿 LayerFilter 表示不限制。
    /// 使用者仍须证明其查询语义、层关系及区间依赖已覆盖，不能代替通用世界恢复。
    /// </summary>
    public interface ICollisionShapeSnapshotSource
    {
        /// <summary>
        /// 返回独立的查询后端构造选项，不暴露原世界的可变配置。
        /// </summary>
        CollisionWorldOptions CaptureQueryOptions();

        /// <summary>
        /// 返回所选层的单调修订，同时追加完整构造值；空集合与缺少能力不同。
        /// </summary>
        long CaptureShapes(int includeMask, List<CollisionShapeState> destination);
    }

    /*
     * 修订属于碰撞数据，不含帧、协议或同步模式。各层记录最后一次数据修改，
     * 选中层的最大值可检测跨读取的增删和改回，单位层移动不污染静态障碍层。
     */
    /// <summary>
    /// 记录各层最后一次形状数据修改的单调修订，供按层比较两次截面是否发生变化。
    /// </summary>
    internal sealed class CollisionShapeRevisions
    {
        private readonly long[] _layers = new long[64];
        private long _next;
        internal void Touch(int layer)
        {
            var revision = checked(++_next);
            if (layer < 0 || layer >= _layers.Length)
                for (var i = 0; i < _layers.Length; i++) _layers[i] = revision;
            else _layers[layer] = revision;
        }
        internal long Read(int mask)
        {
            var filter = new LayerFilter(mask);
            long result = 0;
            for (var i = 0; i < _layers.Length; i++)
                if (filter.IsLayerIncluded(i)) result = Math.Max(result, _layers[i]);
            return result;
        }
    }
}

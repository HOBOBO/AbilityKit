using System;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 碰撞世界调试形状数据
    /// 用于编辑器可视化调试
    /// </summary>
    public readonly struct CollisionWorldDebugShape
    {
        /// <summary>
        /// 世界内的碰撞体句柄，可用于把诊断形状与运行时条目关联起来。
        /// </summary>
        public Core.Mathematics.ColliderId Id { get; }
        /// <summary>
        /// 已转换到世界空间的形状，不需要绘制端再次施加变换。
        /// </summary>
        public Core.Mathematics.ColliderShape WorldShape { get; }
        /// <summary>
        /// 碰撞体登记的层，可用于诊断显示分类。
        /// </summary>
        public int LayerId { get; }

        /// <summary>
        /// 保存调用方已取得的碰撞体句柄、世界形状和层。
        /// </summary>
        public CollisionWorldDebugShape(Core.Mathematics.ColliderId id, in Core.Mathematics.ColliderShape worldShape, int layerId)
        {
            Id = id;
            WorldShape = worldShape;
            LayerId = layerId;
        }
    }

    /// <summary>
    /// 碰撞世界调试视图接口
    /// </summary>
    public interface ICollisionWorldDebugView
    {
        /// <summary>
        /// 将当前可查看的世界形状追加到非空列表，返回本次追加数。
        /// </summary>
        int CopyWorldShapes(System.Collections.Generic.List<CollisionWorldDebugShape> results);
    }

    /// <summary>
    /// 碰撞世界层关系接口
    /// 用于外部配置层关系矩阵
    /// </summary>
    public interface ICollisionLayerRelation
    {
        /// <summary>
        /// 设置两个层之间的碰撞关系
        /// </summary>
        void SetRelation(int layerA, int layerB, Core.Mathematics.CollisionResponse response);

        /// <summary>
        /// 获取两个层之间的碰撞关系
        /// </summary>
        Core.Mathematics.CollisionResponse GetRelation(int layerA, int layerB);

        /// <summary>
        /// 检查两个层之间是否应该检测
        /// </summary>
        bool ShouldDetect(int layerA, int layerB);
    }
}

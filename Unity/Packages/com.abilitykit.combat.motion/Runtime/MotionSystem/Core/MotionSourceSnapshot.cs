using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 来源局部状态的通用值载体。字段解释由具体来源约定；不包含稳定实体身份或来源重建信息。
    /// </summary>
    public struct MotionSourceSnapshot
    {
        /// <summary>
        /// 导出来源时记录的分组编号，用于表达局部快照的来源分组。
        /// </summary>
        public int GroupId;
        /// <summary>
        /// 导出来源时记录的仲裁优先级；是否回写由来源实现决定。
        /// </summary>
        public int Priority;
        /// <summary>
        /// 导出时记录的叠加方式，不能单独标识具体来源类型。
        /// </summary>
        public MotionStacking Stacking;
        /// <summary>
        /// 导出时记录的活动标记；并非所有实现都从该字段恢复活动状态。
        /// </summary>
        public bool IsActive;
        /// <summary>
        /// 可供来源存储当前计时值，未使用时保留默认值。
        /// </summary>
        public float Time;
        /// <summary>
        /// 可供来源存储剩余计时时长，取值由具体来源约定。
        /// </summary>
        public float TimeLeft;
        /// <summary>
        /// 来源自定义整数槽，可存储进度索引或枚举编码。
        /// </summary>
        public int Index;
        /// <summary>
        /// 来源自定义的第一个向量槽，例如基础移动的输入。
        /// </summary>
        public Vec3 Vector0;
        /// <summary>
        /// 来源自定义的第二个向量槽。
        /// </summary>
        public Vec3 Vector1;
        /// <summary>
        /// 来源自定义的第一个浮点槽，例如基础移动的速度。
        /// </summary>
        public float Float0;
        /// <summary>
        /// 来源自定义的第二个浮点槽，例如路径来源的到达阈值。
        /// </summary>
        public float Float1;
    }
}

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 表示来源完成时应发送的通知类别，不代表碰撞结果。
    /// </summary>
    public enum MotionFinishEvent
    {
        /// <summary>
        /// 不发送到达或耗尽通知。
        /// </summary>
        None = 0,
        /// <summary>
        /// 通知来源已到达；未提供自定义类别时，管线使用此类。
        /// </summary>
        Arrive = 1,
        /// <summary>
        /// 通知来源已到时限或被实现判定为耗尽。
        /// </summary>
        Expired = 2,
    }

    /// <summary>
    /// 可选接口，供来源选择由管线发送的完成通知类型。
    /// </summary>
    public interface IMotionFinishEventSource
    {
        /// <summary>
        /// 来源由活动转为非活动后，管线在完成通知阶段读取的类别。
        /// </summary>
        MotionFinishEvent FinishEvent { get; }
    }
}

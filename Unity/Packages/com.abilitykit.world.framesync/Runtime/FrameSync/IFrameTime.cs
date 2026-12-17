using System;

namespace AbilityKit.Ability.FrameSync
{
    /// <summary>
    /// 提供模拟帧及以秒为单位的时间视图，不负责推进世界。
    /// </summary>
    public interface IFrameTime
    {
        /// <summary>
        /// 获取时钟当前对应的模拟帧号。
        /// </summary>
        FrameIndex Frame { get; }
        /// <summary>
        /// 获取最近一次推进或对齐所用的步长，单位为秒。
        /// </summary>
        float DeltaTime { get; }
        /// <summary>
        /// 获取当前模拟时刻，单位为秒，不是墙钟时间。
        /// </summary>
        float Time { get; }

        /// <summary>
        /// 将帧号转换为以帧零为原点的模拟时间，单位为秒。
        /// </summary>
        float FrameToTime(FrameIndex frame);
        /// <summary>
        /// 将以秒为单位的模拟时间换算为帧号；边界取整由实现定义。
        /// </summary>
        FrameIndex TimeToFrame(float time);
    }
}

using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Trajectory
{
    /// <summary>
    /// 按从起点算起的秒数采样三维位置和可选朝向的轨迹契约。
    /// </summary>
    public interface ITrajectory3D
    {
        /// <summary>
        /// 轨迹的总时长，单位为秒。
        /// </summary>
        float Duration { get; }

        /// <summary>
        /// 返回指定轨迹时间的位置；时间原点为轨迹起点。
        /// </summary>
        /// <param name="time">从轨迹起点算起的时间，单位为秒。</param>
        /// <returns>轨迹定义的坐标系中的采样位置。</returns>
        Vec3 SamplePosition(float time);

        /// <summary>
        /// 尝试取得指定时间的轨迹朝向。
        /// </summary>
        /// <param name="time">从轨迹起点算起的时间，单位为秒。</param>
        /// <param name="forward">采样得到的朝向，仅在返回真时使用。</param>
        /// <returns>轨迹能为该次采样提供朝向时返回真。</returns>
        bool TrySampleForward(float time, out Vec3 forward);
    }
}

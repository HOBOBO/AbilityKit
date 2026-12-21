using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Collision
{
    /// <summary>
    /// 由宿主实现的运动碰撞查询契约，负责扫掠、终点重叠与脱离障碍的投影，不提交运动状态。
    /// </summary>
    public interface IMotionCollisionWorld
    {
        /// <summary>
        /// 沿期望位移扫掠移动体；遇到阻挡时提供命中和本段允许通过的位移。
        /// </summary>
        /// <param name="moverId">移动体标识，供后端识别自身或应用宿主过滤。</param>
        /// <param name="start">扫掠起点的世界坐标。</param>
        /// <param name="desiredDelta">本次扫掠的世界空间位移，而不是单位方向。</param>
        /// <param name="radius">用于障碍检测的移动体半径。</param>
        /// <param name="obstacleMask">候选障碍的层掩码。</param>
        /// <param name="ignoreMask">应排除的层掩码。</param>
        /// <param name="hit">返回真时的阻挡命中。</param>
        /// <param name="appliedDelta">返回真时允许通过的本段位移；返回假时求解器直接采用期望位移。</param>
        /// <returns>本段位移被障碍阻挡时返回真。</returns>
        bool Sweep(
            int moverId,
            in Vec3 start,
            in Vec3 desiredDelta,
            float radius,
            int obstacleMask,
            int ignoreMask,
            out MotionHit hit,
            out Vec3 appliedDelta);

        /// <summary>
        /// 判断按半径放置在世界位置的移动体是否与通过过滤的障碍重叠；不检查到达该点的路径。
        /// </summary>
        bool Overlap(
            int moverId,
            in Vec3 position,
            float radius,
            int obstacleMask,
            int ignoreMask);

        /// <summary>
        /// 尝试将候选位置投影到没有障碍重叠的世界位置；只有成功时才使用输出位置。
        /// </summary>
        bool TryProjectToFree(
            int moverId,
            in Vec3 position,
            float radius,
            int obstacleMask,
            int ignoreMask,
            out Vec3 projectedPosition);

        /// <summary>
        /// 沿位移方向把落点投影到障碍物边界外：当 <paramref name="to"/> 落在障碍物内时，
        /// 沿 <c>to→from</c> 方向找到最近的出墙点（障碍物沿位移连线的边界）。
        /// 用于穿墙位移（blink/pass-wall）终点落墙内的修正。
        /// </summary>
        bool TryProjectToFreeDirectional(
            int moverId,
            in Vec3 from,
            in Vec3 to,
            float radius,
            int obstacleMask,
            int ignoreMask,
            out Vec3 projectedPosition);
    }
}

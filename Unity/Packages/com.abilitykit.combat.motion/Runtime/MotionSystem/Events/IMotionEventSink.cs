using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Collision;

namespace AbilityKit.Combat.MotionSystem.Events
{
    /// <summary>
    /// 接收运动管线的命中与来源结束通知；结束通知与位置提交后的命中通知有不同的时机。
    /// </summary>
    public interface IMotionEventSink
    {
        /// <summary>
        /// 求解结果报告阻挡且管线已提交本步位置、速度和时间后调用。
        /// </summary>
        void OnHit(int id, in MotionState state, in MotionHit hit);
        /// <summary>
        /// 轨迹等来源在推进中结束时调用，此时本步位置尚未求解和提交，不保证真实位置已到目标。
        /// </summary>
        void OnArrive(int id, in MotionState state);
        /// <summary>
        /// 计时型来源在推进中到期时调用，此时本步最后一段位移尚未求解和提交。
        /// </summary>
        void OnExpired(int id, in MotionState state);
    }
}

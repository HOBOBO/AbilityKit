using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 管线中可推进的位移来源，声明仲裁参数并贡献期望位移，不负责管线的最终碰撞解算。
    /// </summary>
    public interface IMotionSource
    {
        /// <summary>
        /// 用于组内仲裁、组间抑制及碰撞策略优先级选择的分组编号。
        /// </summary>
        int GroupId { get; }

        /// <summary>
        /// 决定来源的贡献是否可与同组其他来源叠加。
        /// </summary>
        MotionStacking Stacking { get; }

        /// <summary>
        /// 用于管线排序和组内非叠加来源仲裁的优先级，数值越大越优先。
        /// </summary>
        int Priority { get; }
        /// <summary>
        /// 是否仍可推进；已不活动的来源由管线在后续扫描中移除。
        /// </summary>
        bool IsActive { get; }

        /// <summary>
        /// 使用当前实体状态与步长推进来源，可更新状态并把位移贡献合入累计值。
        /// </summary>
        /// <param name="id">本次推进的实体标识。</param>
        /// <param name="state">管线和来源共享的当前运动状态。</param>
        /// <param name="dt">宿主提供的本步骤时长，单位为秒。</param>
        /// <param name="outDesiredDelta">已有来源贡献的累计期望位移，由本来源按需更新。</param>
        void Tick(int id, ref MotionState state, float dt, ref Vec3 outDesiredDelta);

        /// <summary>
        /// 请求停止来源的运动贡献；具体实现决定是变为非活动还是仅清空输入。
        /// </summary>
        void Cancel();
    }
}

using System;
using AbilityKit.Combat.MotionSystem.Constraints;
using AbilityKit.Combat.MotionSystem.Core;

namespace AbilityKit.Combat.MotionSystem.Collision
{
    /// <summary>
    /// 接收求解器的约束异常和终点重叠诊断；不同于游戏逻辑消费的运动事件。
    /// </summary>
    public interface IMotionSolverDiagnostics
    {
        /// <summary>
        /// 约束提供器抛出异常后同步调用；正常返回后求解器使用禁用的基础约束继续。
        /// </summary>
        void OnConstraintsProviderException(int moverId, in MotionState state, in MotionOutput input, float dt, Exception exception);

        /// <summary>
        /// 候选终点发生重叠并处理后同步调用；状态表示求解起点，不是修正后的位置。
        /// </summary>
        /// <param name="moverId">当前移动体的标识。</param>
        /// <param name="state">用于终点计算的起点状态。</param>
        /// <param name="constraints">实际使用的碰撞约束。</param>
        /// <param name="policy">本次使用的终点重叠策略。</param>
        /// <param name="resolved">策略是否接受结果；允许留在障碍内时也可以为真。</param>
        void OnEndOverlapResolved(int moverId, in MotionState state, in MotionCollisionConstraints constraints, MotionEndOverlapPolicy policy, bool resolved);
    }
}

using AbilityKit.Combat.MotionSystem.Core;

namespace AbilityKit.Combat.MotionSystem.Collision
{
    /// <summary>
    /// 将管线合成的期望位移解析为实际采用的位移及可选命中，不负责写回实体状态。
    /// </summary>
    public interface IMotionSolver
    {
        /// <summary>
        /// 求解一个移动体的一次运动步。
        /// </summary>
        /// <param name="id">移动体标识。</param>
        /// <param name="state">求解前的运动状态。</param>
        /// <param name="input">本次运动的期望位移及碰撞策略选择。</param>
        /// <param name="dt">本次运动步长，单位为秒。</param>
        /// <returns>由调用方用于提交位置的位移和命中信息。</returns>
        MotionSolveResult Solve(int id, in MotionState state, in MotionOutput input, float dt);
    }

    /// <summary>
    /// 不执行碰撞或限位计算，原样接受期望位移的求解器。
    /// </summary>
    public sealed class NoMotionSolver : IMotionSolver
    {
        /// <summary>
        /// 可在多个运动管线之间共享的无状态实例。
        /// </summary>
        public static readonly NoMotionSolver Instance = new NoMotionSolver();

        private NoMotionSolver() { }

        /// <summary>
        /// 原样返回输入位移，并标记无命中；不使用移动体、状态或步长参数。
        /// </summary>
        public MotionSolveResult Solve(int id, in MotionState state, in MotionOutput input, float dt)
        {
            return MotionSolveResult.NoHit(input.DesiredDelta);
        }
    }
}

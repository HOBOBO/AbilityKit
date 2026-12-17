using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 保存来源分组、叠加模式和优先级的基类；活动状态与推进由子类定义。
    /// </summary>
    public abstract class BaseMotionSource : IMotionSource
    {
        /// <summary>
        /// 初始化来源的分组和仲裁参数；基类不更改这些值。
        /// </summary>
        protected BaseMotionSource(int groupId, MotionStacking stacking, int priority)
        {
            GroupId = groupId;
            Stacking = stacking;
            Priority = priority;
        }

        /// <summary>
        /// 用于同组仲裁和跨组抑制的分组编号。
        /// </summary>
        public int GroupId { get; }

        /// <summary>
        /// 来源在组内采用的叠加或排他方式。
        /// </summary>
        public MotionStacking Stacking { get; }

        /// <summary>
        /// 与同组非叠加来源竞争时使用的优先级，数值越大越优先。
        /// </summary>
        public int Priority { get; }

        /// <summary>
        /// 由具体来源决定是否仍可推进。
        /// </summary>
        public abstract bool IsActive { get; }

        /// <summary>
        /// 按当前步长更新来源，并对累计的期望位移作出贡献。
        /// </summary>
        public abstract void Tick(int id, ref MotionState state, float dt, ref Vec3 outDesiredDelta);

        /// <summary>
        /// 请求取消来源；结束方式由具体实现决定，不负责从管线移除来源。
        /// </summary>
        public abstract void Cancel();
    }
}

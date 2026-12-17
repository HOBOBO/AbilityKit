#nullable enable
using AbilityKit.Deterministic;

namespace AbilityKit.HFSM.Runtime
{
    /// <summary>
    /// 定义按状态声明的进入与退出逻辑动作，与转换动作分开绑定。
    /// </summary>
    public interface IStateLifecycleAction<in TOwner>
    {
        /// <summary>
        /// 在指定状态的进入阶段同步执行动作。
        /// </summary>
        void OnEnter(TOwner owner, string stateId, in TickContext context);

        /// <summary>
        /// 在指定状态的退出阶段同步执行动作。
        /// </summary>
        void OnExit(TOwner owner, string stateId, in TickContext context);
    }
}

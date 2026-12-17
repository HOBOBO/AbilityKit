#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 定义状态行为的同步生命周期钩子；所有者和逻辑时钟由宿主提供。
    /// </summary>
    public interface IRuntimeState<in TOwner>
    {
        /// <summary>
        /// 状态进入时初始化本次活动所需的行为状态。
        /// </summary>
        void OnEnter(TOwner owner, in TickContext context);

        /// <summary>
        /// 在状态获得本次推进时执行状态逻辑，当前帧和增量由上下文提供。
        /// </summary>
        void OnTick(TOwner owner, in TickContext context);

        /// <summary>
        /// 在非强制转换等待退出许可时接收退出请求；这不是实际退出通知。
        /// </summary>
        void OnExitRequested(TOwner owner, in TickContext context);

        /// <summary>
        /// 判断行为目前是否允许受退出审批约束的转换继续；强制转换可绕过此检查。
        /// </summary>
        bool CanExit(TOwner owner, in TickContext context);

        /// <summary>
        /// 状态实际退出时结束本次活动；结构快照恢复不会调用退出钩子。
        /// </summary>
        void OnExit(TOwner owner, in TickContext context);
    }
}

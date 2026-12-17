#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 提供可按需重写的空状态行为，默认允许退出。
    /// </summary>
    public abstract class RuntimeStateBase<TOwner> : IRuntimeState<TOwner>
    {
        /// <summary>
        /// 默认进入钩子不执行操作。
        /// </summary>
        public virtual void OnEnter(TOwner owner, in TickContext context)
        {
        }

        /// <summary>
        /// 默认推进钩子不执行操作。
        /// </summary>
        public virtual void OnTick(TOwner owner, in TickContext context)
        {
        }

        /// <summary>
        /// 默认退出请求钩子不执行操作。
        /// </summary>
        public virtual void OnExitRequested(TOwner owner, in TickContext context)
        {
        }

        /// <summary>
        /// 默认返回允许退出；可重写以延迟非强制退出。
        /// </summary>
        public virtual bool CanExit(TOwner owner, in TickContext context) => true;

        /// <summary>
        /// 默认退出钩子不执行操作。
        /// </summary>
        public virtual void OnExit(TOwner owner, in TickContext context)
        {
        }
    }
}

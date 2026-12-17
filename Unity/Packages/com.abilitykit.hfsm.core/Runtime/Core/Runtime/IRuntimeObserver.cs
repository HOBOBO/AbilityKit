#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 提供只读观察入口。运行时隔离观察回调的异常；观察器不应修改模拟状态或重入执行。
    /// </summary>
    public interface IRuntimeObserver
    {
        /// <summary>
        /// 同步接收一次运行时通知；当前通知的观察器顺序按分派开始时的列表确定。
        /// </summary>
        void OnRuntimeEvent(in RuntimeEvent runtimeEvent);
    }
}

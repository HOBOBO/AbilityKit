#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 表示当前运行时已故障，不能继续常规推进。
    /// </summary>
    public sealed class RuntimeFaultedException : InvalidOperationException
    {
        /// <summary>
        /// 创建说明可恢复有效快照或重建运行时的异常。
        /// </summary>
        public RuntimeFaultedException()
            : base("The HFSM runtime is faulted. Restore a valid snapshot or create a new runtime before continuing.")
        {
        }
    }
}

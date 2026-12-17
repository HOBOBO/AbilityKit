#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 可选的状态私有快照契约。运行时在恢复前先校验结构与全部参与者载荷，不自动保存宿主或外部服务。
    /// </summary>
    public interface IStateSnapshotParticipant
    {
        /// <summary>
        /// 返回当前状态导出的载荷版本，供校验和恢复时使用。
        /// </summary>
        int SnapshotVersion { get; }

        /// <summary>
        /// 导出状态拥有的私有载荷，不替代外层运行时结构快照。
        /// </summary>
        string CaptureSnapshot();

        /// <summary>
        /// 在不改变参与者状态的前提下检查版本和载荷；无效时抛出异常拒绝恢复。
        /// </summary>
        void ValidateSnapshot(int version, string payload);

        /// <summary>
        /// 导入已校验的私有载荷；若导入抛出异常，运行时进入故障状态，不保证撤销先前导入。
        /// </summary>
        void RestoreSnapshot(int version, string payload);
    }
}

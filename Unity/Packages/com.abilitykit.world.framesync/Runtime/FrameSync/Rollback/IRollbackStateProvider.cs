using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 定义帧同步检查点中一个数据提供器的导出和恢复，不是状态同步的快照导入入口。
    /// </summary>
    public interface IRollbackStateProvider
    {
        /// <summary>
        /// 获取在同一回滚注册表中标识提供器的键，用于匹配检查点条目。
        /// </summary>
        int Key { get; }

        /// <summary>
        /// 捕获提供器负责的回滚数据；返回的字节应能脱离活动状态独立用于重演。
        /// </summary>
        byte[] Export(FrameIndex frame);

        /// <summary>
        /// 从指定检查点帧的载荷恢复本提供器负责的状态。
        /// </summary>
        void Import(FrameIndex frame, byte[] payload);
    }

    /// <summary>
    /// 可选的单条目只读预检；协调器在任何提供器导入之前执行此阶段。
    /// 实现不得修改运行时状态。
    /// </summary>
    public interface IRollbackStatePreflightProvider
    {
        /// <summary>
        /// 检查给定帧的条目是否可导入；发现不兼容时抛出异常，不执行恢复。
        /// </summary>
        void ValidateImport(FrameIndex frame, byte[] payload);
    }

    /// <summary>
    /// 可选的跨条目预检，用于验证多个提供器之间的关联约束。
    /// 协调器在首次导入前执行；实现不得改变运行时状态，调用结束后不得保留上下文。
    /// </summary>
    public interface IRollbackSnapshotPreflightProvider
    {
        /// <summary>
        /// 读取目标检查点及在场提供器的相关数据，拒绝不满足跨条目约束的恢复请求。
        /// </summary>
        void ValidateSnapshot(RollbackSnapshotPreflightContext context);
    }

    /// <summary>
    /// 标记负责对象存在性和结构关系恢复的提供器。
    /// 全部预检成功后，协调器优先导入此类提供器，再导入普通字段状态。
    /// </summary>
    public interface IRollbackStructureRestoreProvider : IRollbackStateProvider
    {
    }
}

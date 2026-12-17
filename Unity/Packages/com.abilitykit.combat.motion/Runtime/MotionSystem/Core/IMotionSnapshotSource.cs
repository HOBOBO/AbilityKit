namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 可选的来源局部值快照接口，不负责重建来源、恢复管线成员或验证世界检查点。
    /// </summary>
    public interface IMotionSnapshotSource
    {
        /// <summary>
        /// 将实现选定的局部字段写入快照；返回假表示本次未导出有效快照。
        /// </summary>
        bool ExportSnapshot(out MotionSourceSnapshot snapshot);

        /// <summary>
        /// 尝试将与本实现配对的局部快照恢复到已有来源；字段适用性由具体实现决定。
        /// </summary>
        bool ImportSnapshot(in MotionSourceSnapshot snapshot);
    }
}

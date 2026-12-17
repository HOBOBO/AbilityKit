using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 描述归属某个世界且可能携带快照的信封，不规定同步时钟或恢复策略。
    /// </summary>
    public interface ISnapshotEnvelope
    {
        /// <summary>
        /// 获取信封所属的世界标识。
        /// </summary>
        WorldId WorldId { get; }

        /// <summary>
        /// 获取随信封携带的快照；没有快照时不含值。
        /// </summary>
        WorldStateSnapshot? Snapshot { get; }
    }
}

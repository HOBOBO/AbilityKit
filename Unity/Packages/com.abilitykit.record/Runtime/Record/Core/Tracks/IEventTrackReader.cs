using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义按帧读取轨道事件的入口。
    /// </summary>
    public interface IEventTrackReader
    {
        /// <summary>
        /// 查询指定帧的事件集合；不要求实现返回独立快照。
        /// </summary>
        bool TryGetEvents(FrameIndex frame, out IReadOnlyList<RecordEvent> events);
    }
}

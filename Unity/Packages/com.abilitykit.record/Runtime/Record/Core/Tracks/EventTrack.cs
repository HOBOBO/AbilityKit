using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 在内存中按帧保存事件，同帧事件保持追加顺序，不提供跨线程同步。
    /// </summary>
    [Serializable]
    public sealed class EventTrack : IEventTrackWriter, IEventTrackReader
    {
        private readonly Dictionary<int, List<RecordEvent>> _eventsByFrame = new Dictionary<int, List<RecordEvent>>();

        /// <summary>
        /// 返回内部可变字典而非副本；直接修改会影响后续查询和导出。
        /// </summary>
        public Dictionary<int, List<RecordEvent>> Export()
        {
            return _eventsByFrame;
        }

        /// <summary>
        /// 将事件追加到对应帧的列表，不复制负载数组，也不去重。
        /// </summary>
        public void Append(FrameIndex frame, RecordEventType eventType, byte[] payload)
        {
            if (!_eventsByFrame.TryGetValue(frame.Value, out var list) || list == null)
            {
                list = new List<RecordEvent>(2);
                _eventsByFrame[frame.Value] = list;
            }

            list.Add(new RecordEvent(frame, eventType, payload));
        }

        /// <summary>
        /// 返回该帧的原列表作为只读接口而非快照；未找到时返回假和空列表。
        /// </summary>
        public bool TryGetEvents(FrameIndex frame, out IReadOnlyList<RecordEvent> events)
        {
            if (_eventsByFrame.TryGetValue(frame.Value, out var list) && list != null)
            {
                events = list;
                return true;
            }

            events = Array.Empty<RecordEvent>();
            return false;
        }
    }
}

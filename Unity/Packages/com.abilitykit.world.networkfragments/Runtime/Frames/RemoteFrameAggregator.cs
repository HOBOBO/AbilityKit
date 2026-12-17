using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Core.Collections;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 将收到的帧包按帧号分别汇集为输入和快照信封，不负责去重、推进时钟或恢复世界。
    /// </summary>
    /// <remarks>
    /// 实例只按帧号分组，不按世界区分；调用方应为不同世界分别聚合，并串行访问实例。
    /// </remarks>
    public sealed class RemoteFrameAggregator
    {
        private readonly Dictionary<int, List<PlayerInputCommand>> _inputsByFrame = new Dictionary<int, List<PlayerInputCommand>>(256);
        private readonly Dictionary<int, List<ISnapshotEnvelope>> _envelopesByFrame = new Dictionary<int, List<ISnapshotEnvelope>>(256);
        private readonly SortedIntSet _inputFrames = new SortedIntSet(256);
        private readonly SortedIntSet _snapshotFrames = new SortedIntSet(256);

        /// <summary>
        /// 追加帧包中的输入和可用快照信封，忽略空包和负帧号。
        /// 同帧数据按追加顺序保留，输入在包内仍按原顺序排列。
        /// </summary>
        public void AddPacket(FramePacket packet)
        {
            if (packet == null) return;

            var frame = packet.Frame.Value;
            if (frame < 0) return;

            if (packet.Inputs != null && packet.Inputs.Count > 0)
            {
                if (!_inputsByFrame.TryGetValue(frame, out var list) || list == null)
                {
                    list = new List<PlayerInputCommand>(packet.Inputs.Count);
                    _inputsByFrame[frame] = list;
                    _inputFrames.Add(frame);
                }

                for (int i = 0; i < packet.Inputs.Count; i++)
                {
                    list.Add(packet.Inputs[i]);
                }
            }

            if (packet.Snapshot.HasValue)
            {
                if (!_envelopesByFrame.TryGetValue(frame, out var list) || list == null)
                {
                    list = new List<ISnapshotEnvelope>(4);
                    _envelopesByFrame[frame] = list;
                    _snapshotFrames.Add(frame);
                }

                list.Add(packet);
            }
        }

        /// <summary>
        /// 将指定帧已汇集的输入复制到数组；无输入时返回空数组，不移除缓存。
        /// </summary>
        public RemoteInputFrame BuildInputFrame(FrameIndex frame)
        {
            var f = frame.Value;
            if (_inputsByFrame.TryGetValue(f, out var list) && list != null && list.Count > 0)
            {
                return new RemoteInputFrame(frame, list.ToArray());
            }

            return new RemoteInputFrame(frame, Array.Empty<PlayerInputCommand>());
        }

        /// <summary>
        /// 为指定帧构造快照信封数组；无信封时返回空数组，不移除缓存或深拷贝信封。
        /// </summary>
        public RemoteSnapshotFrame BuildSnapshotFrame(FrameIndex frame)
        {
            var f = frame.Value;
            if (_envelopesByFrame.TryGetValue(f, out var list) && list != null && list.Count > 0)
            {
                return new RemoteSnapshotFrame(frame, list.ToArray());
            }

            return new RemoteSnapshotFrame(frame, Array.Empty<ISnapshotEnvelope>());
        }

        /// <summary>
        /// 移除帧号严格小于保留边界的输入和快照分组，不限制后续追加的帧号。
        /// </summary>
        public void TrimBefore(int minFrameInclusive)
        {
            TrimDictionaryBefore(_inputsByFrame, _inputFrames, minFrameInclusive);
            TrimDictionaryBefore(_envelopesByFrame, _snapshotFrames, minFrameInclusive);
        }

        /// <summary>
        /// 清空所有输入与快照分组及其帧号索引，以便重新聚合。
        /// </summary>
        public void Clear()
        {
            _inputsByFrame.Clear();
            _envelopesByFrame.Clear();
            _inputFrames.Clear();
            _snapshotFrames.Clear();
        }

        private static void TrimDictionaryBefore<T>(
            Dictionary<int, List<T>> values,
            SortedIntSet frames,
            int minFrameInclusive)
        {
            var removeCount = frames.LowerBound(minFrameInclusive);
            for (var index = 0; index < removeCount; index++)
            {
                values.Remove(frames[index]);
            }

            if (removeCount > 0) frames.RemoveRange(0, removeCount);
        }
    }
}

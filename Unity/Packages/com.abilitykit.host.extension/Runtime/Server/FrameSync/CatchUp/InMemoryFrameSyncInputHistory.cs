using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 按世界和帧存储输入引用；无自动容量淘汰，需由调用方串行维护与裁剪。
    /// </summary>
    public sealed class InMemoryFrameSyncInputHistory : IFrameSyncInputHistory
    {
        /// <summary>
        /// 按帧号升序维护单个世界的输入批次索引。
        /// </summary>
        private sealed class WorldBuffer
        {
            public readonly SortedDictionary<int, PlayerInputCommand[]> InputsByFrame = new SortedDictionary<int, PlayerInputCommand[]>();
        }

        private readonly Dictionary<WorldId, WorldBuffer> _buffers = new Dictionary<WorldId, WorldBuffer>();

        /// <summary>
        /// 写入或替换指定帧的数组引用；历史保留期间调用方不得改写输入内容。
        /// </summary>
        public void Append(WorldId worldId, FrameIndex frame, PlayerInputCommand[] inputs)
        {
            if (!_buffers.TryGetValue(worldId, out var buf))
            {
                buf = new WorldBuffer();
                _buffers[worldId] = buf;
            }

            buf.InputsByFrame[frame.Value] = inputs;
        }

        /// <summary>
        /// 移除小于或等于给定帧的条目；虽保留旧参数名，实际不保留边界帧。
        /// </summary>
        public void TrimBefore(WorldId worldId, FrameIndex frameExclusive)
        {
            if (!_buffers.TryGetValue(worldId, out var buf)) return;

            var keys = buf.InputsByFrame.Keys;
            var toRemove = new List<int>();
            foreach (var k in keys)
            {
                if (k <= frameExclusive.Value) toRemove.Add(k);
                else break;
            }

            for (int i = 0; i < toRemove.Count; i++) buf.InputsByFrame.Remove(toRemove[i]);
        }

        /// <summary>
        /// 仅在左开右闭区间非空且每一帧都已记录时返回载荷。
        /// 新建外层逐帧数组，复用历史中的每帧数组；缺帧时返回假，输出为默认值。
        /// </summary>
        public bool TryBuildCatchUp(in FrameSyncCatchUpRequest request, out FrameSyncCatchUpPayload payload)
        {
            if (!_buffers.TryGetValue(request.WorldId, out var buf))
            {
                payload = default;
                return false;
            }

            var from = request.FromFrameExclusive.Value;
            var to = request.ToFrameInclusive.Value;
            if (to <= from)
            {
                payload = default;
                return false;
            }

            var list = new List<PlayerInputCommand[]>(to - from);
            var startFrame = from + 1;
            for (int f = startFrame; f <= to; f++)
            {
                if (!buf.InputsByFrame.TryGetValue(f, out var inputs))
                {
                    payload = default;
                    return false;
                }
                list.Add(inputs);
            }

            payload = new FrameSyncCatchUpPayload(request.WorldId, new FrameIndex(startFrame), list.ToArray());
            return true;
        }
    }
}

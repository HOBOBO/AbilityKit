using System;
using System.Collections.Generic;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 编辑器按固定帧率播放的表现数据，不用于驱动或恢复战斗模拟。
    /// </summary>
    public sealed class PreviewTimeline<TFrame>
    {
        /// <summary>
        /// 每秒播放的帧数。
        /// </summary>
        public int TickRate { get; }

        /// <summary>
        /// 按播放顺序排列的帧，索引从零开始。
        /// </summary>
        public IReadOnlyList<TFrame> Frames { get; }

        /// <summary>
        /// 接收非空帧列表的所有权；不复制列表或负载，调用方封装后不得继续修改。
        /// </summary>
        public PreviewTimeline(int tickRate, List<TFrame> frames)
        {
            if (tickRate <= 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            if (frames.Count == 0) throw new ArgumentException("预览至少需要一帧。", nameof(frames));
            TickRate = tickRate;
            Frames = frames.AsReadOnly();
        }
    }
}

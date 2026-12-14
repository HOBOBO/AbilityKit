#if UNITY_EDITOR
using System;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 计划时间的可见区间；像素换算不依赖战斗帧率。
    /// </summary>
    internal readonly struct SpatialTimelineRange
    {
        internal readonly int Start, Span;
        internal int End => Start + Span;

        internal SpatialTimelineRange(int start, int span) => (Start, Span) = (start, span);

        internal bool Contains(int time) => time >= Start && time <= End;

        internal double Ratio(int time) => (time - (double)Start) / Span;

        internal int TimeAt(double ratio) => Start + (int)Math.Round(Span * Math.Max(0, Math.Min(1, ratio)));

        internal int DragTime(int time, double ratioDelta) => TimeAt(Ratio(time) + ratioDelta);

        internal SpatialTimelineRange Zoom(int fullSpan, int anchor, bool zoomIn)
        {
            var span = (int)Math.Min(fullSpan, zoomIn ? Math.Max(100, Span / 2) : Span * 2L);
            var focus = Contains(anchor) ? anchor : TimeAt(.5);
            return At((long)Math.Round(focus - Ratio(focus) * span), span, fullSpan);
        }

        internal SpatialTimelineRange Reveal(int time, int fullSpan) => Contains(time)
            ? this : At(time - Span / 2L, Span, fullSpan);

        internal static SpatialTimelineRange At(long start, int span, int fullSpan)
        {
            span = Math.Min(span, fullSpan);
            return new SpatialTimelineRange((int)Math.Max(0, Math.Min(fullSpan - span, start)), span);
        }
    }
}
#endif

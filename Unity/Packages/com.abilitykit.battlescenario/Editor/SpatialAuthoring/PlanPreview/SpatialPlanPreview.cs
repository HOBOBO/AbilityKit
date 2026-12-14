#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 从当前草稿的输入投影读取可确定的空间意图，不模拟位置、命中或生效帧。
    /// </summary>
    internal sealed class SpatialPlanPreview
    {
        internal const int RadiusMs = 750, NearbyLimit = 6;

        internal sealed class Entry
        {
            internal readonly SpatialInput Input;
            internal readonly int Time;
            internal readonly bool Selected;
            internal Vector3? Origin, Point, Direction, Target;
            internal string? Note;
            internal bool HasWarning, StopsMove;

            internal Entry(SpatialInput input, int time, bool selected) => (Input, Time, Selected) = (input, time, selected);

            internal string Caption => $"{Time} ms · {Input.Actor ?? "全局"} · {(StopsMove ? "零方向移动" : SpatialTimeline.Label(Input))}";
        }

        internal static Entry[] Build(SpatialDraft draft, int cursor, SpatialInput? selected, Func<SpatialInput, int> displayTime,
            bool nearby = true, Vector3? previewPoint = null, Vector3? previewDirection = null)
        {
            var entries = draft.Inputs.Select(input => new Entry(input, displayTime(input), ReferenceEquals(input.Block, selected?.Block)))
                .Where(entry => entry.Time >= 0 && (entry.Selected || nearby && Math.Abs((long)entry.Time - cursor) <= RadiusMs))
                .OrderByDescending(entry => entry.Selected).ThenBy(entry => Math.Abs((long)entry.Time - cursor)).ThenBy(entry => entry.Time)
                .Take(NearbyLimit + 1).ToArray();
            if (entries.Length > NearbyLimit && !entries[0].Selected) Array.Resize(ref entries, NearbyLimit);
            foreach (var entry in entries) Resolve(draft, entry, entry.Selected ? previewPoint : null, entry.Selected ? previewDirection : null);
            return entries;
        }

        private static void Resolve(SpatialDraft draft, Entry entry, Vector3? previewPoint, Vector3? previewDirection)
        {
            var input = entry.Input;
            var hasSpatialAction = input.Supports(SpatialTool.Point) || input.Supports(SpatialTool.Direction) || input.Supports(SpatialTool.Target);
            if (!hasSpatialAction)
            {
                entry.Note = "没有空间参数可画";
                return;
            }

            var notes = new List<string>();
            entry.Origin = ResolveActor(input.Actor, "操作角色");
            if (input.Supports(SpatialTool.Point))
            {
                var point = previewPoint ?? input.Point;
                if (point is { } value && SpatialDraft.Finite(value)) entry.Point = value;
                else if (point.HasValue || input.Action == "move_to") Warn(point.HasValue ? "落点无效" : "未配置移动目标点");
            }
            if (input.Supports(SpatialTool.Direction))
            {
                var direction = previewDirection ?? input.Direction;
                if (direction is { } vector && SpatialDraft.Finite(vector))
                {
                    var directionScale = Mathf.Max(Mathf.Abs(vector.x), Mathf.Max(Mathf.Abs(vector.y), Mathf.Abs(vector.z)));
                    if (directionScale > 0f) entry.Direction = (vector / directionScale).normalized;
                    else if (input.Action == "move_direction") { entry.StopsMove = true; notes.Add("方向为零，不画箭头"); }
                    else Warn("施法方向为零");
                }
                else if (direction.HasValue || input.Action == "move_direction") Warn(direction.HasValue ? "方向无效" : "未配置移动方向");
            }
            if (input.Supports(SpatialTool.Target) && !string.IsNullOrWhiteSpace(input.Target))
                entry.Target = ResolveActor(input.Target, "目标角色");
            if (input.Action == "cast_skill" && !entry.Point.HasValue && !entry.Direction.HasValue && !entry.Target.HasValue && !entry.HasWarning)
                notes.Add("未显式指定场景瞄准参数");
            if (notes.Count > 0) entry.Note = string.Join("；", notes);

            Vector3? ResolveActor(string? alias, string label)
            {
                if (string.IsNullOrWhiteSpace(alias)) { Warn($"未指定{label}"); return null; }
                var actor = draft.Actor(alias);
                if (actor == null) { Warn($"{label}「{alias}」不存在"); return null; }
                if (actor.Position is { } position && SpatialDraft.Finite(position)) return position;
                Warn($"{label}「{alias}」没有有效参考站位");
                return null;
            }

            void Warn(string note)
            {
                entry.HasWarning = true;
                notes.Add(note);
            }
        }
    }
}
#endif

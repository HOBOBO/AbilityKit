using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Share.Config;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从同一份工作簿构造运动组策略，并用隔离来源采样实际运动管线。
    /// </summary>
    internal static class MobaMotionGroupPreview
    {
        internal const string TableId = "motion_groups";
        internal const int Name = 0, Key = 1, Priority = 2, Stacking = 3, Suppressed = 4;
        internal const int SampleRate = 30;
        internal const int FrameCount = 6 * SampleRate;

        internal enum SourceState { Moving, Paused, Finished }

        internal readonly struct Frame
        {
            internal readonly Vec3 Position;
            internal readonly SourceState Selected;
            internal readonly SourceState Other;

            internal Frame(Vec3 position, SourceState selected, SourceState other)
            {
                Position = position;
                Selected = selected;
                Other = other;
            }
        }

        internal static void VerifyMapping(MobaMappedWorkbook.Table table, string primaryKey)
        {
            if (primaryKey != "Id" || !table.Fields.Select(field => field.Column)
                .SequenceEqual(new[] { "Name", "Key", "DefaultPriority", "Stacking", "SuppressedGroupIds" }) ||
                table.Fields[Key].Editable)
                throw new InvalidDataException("运动组的字段映射与编辑器不一致，请在 Excel 检查配置。");
        }

        internal static MotionGroupMO[] ReadGroups(MobaMappedWorkbook book, MobaMappedWorkbook.Row selected, string[] draft)
        {
            var groups = book.Rows.Select(row => Parse(row.Key, row == selected ? draft : row.Values)).ToArray();
            var ids = new HashSet<int>(groups.Select(group => group.Id));
            if (ids.Count != groups.Length) throw new InvalidDataException("运动组 ID 转为整数后重复。");
            foreach (var group in groups)
            {
                var seen = new HashSet<int>();
                foreach (var id in group.SuppressedGroupIds)
                {
                    if (id == group.Id) throw new InvalidDataException($"运动组 #{id} 不能压制自身。");
                    if (!ids.Contains(id)) throw new InvalidDataException($"运动组 #{group.Id} 引用了不存在的组 #{id}。");
                    if (!seen.Add(id)) throw new InvalidDataException($"运动组 #{group.Id} 重复引用了组 #{id}。");
                }
            }
            return groups;
        }

        internal static IEnumerable<(int OtherId, bool Incoming, bool EnabledByDefault)> Relations(MotionGroupMO[] groups, int selectedId)
        {
            foreach (var group in groups)
            {
                var enabled = group.Stacking == MotionStacking.OverrideLowerPriority;
                if (group.Id == selectedId)
                {
                    foreach (var id in group.SuppressedGroupIds) yield return (id, false, enabled);
                }
                else if (group.SuppressedGroupIds.Contains(selectedId)) yield return (group.Id, true, enabled);
            }
        }

        private static MotionGroupMO Parse(string key, string[] values)
        {
            var id = int.Parse(key, NumberStyles.Integer, CultureInfo.InvariantCulture);
            var priority = int.Parse(values[Priority], NumberStyles.Integer, CultureInfo.InvariantCulture);
            var stacking = int.Parse(values[Stacking], NumberStyles.Integer, CultureInfo.InvariantCulture);
            if (id <= 0 || !Enum.IsDefined(typeof(MotionStacking), stacking))
                throw new InvalidDataException($"运动组 #{key} 的 ID 或组合方式无效。");
            return new MotionGroupMO(new MotionGroupDTO
            {
                Id = id, Name = values[Name], Key = values[Key], DefaultPriority = priority,
                Stacking = stacking, SuppressedGroupIds = MobaMappedWorkbook.ParseIntegerList(values[Suppressed])
            });
        }

        internal static Frame[] Run(MotionGroupMO[] groups, int selectedId, int otherId, Vec3 velocity, float duration, int? otherPriority)
        {
            var selected = groups.Single(group => group.Id == selectedId);
            var policy = new MotionPipelinePolicy();
            foreach (var group in groups)
                policy.SetSuppressedGroups(group.Id, group.SuppressedGroupIds);

            using var pipeline = new MotionPipeline { Policy = policy };
            var selectedSource = new FixedDeltaMotionSource(velocity, duration, selected.DefaultPriority, selected.Id, selected.Stacking);
            pipeline.AddSource(selectedSource);
            FixedDeltaMotionSource otherSource = null;
            if (otherId != 0)
            {
                var other = groups.Single(group => group.Id == otherId);
                otherSource = new FixedDeltaMotionSource(new Vec3(0f, 0f, 2f), 3f,
                    otherPriority ?? other.DefaultPriority, other.Id, other.Stacking);
                pipeline.AddSource(otherSource);
            }

            var frames = new Frame[FrameCount + 1];
            var state = new MotionState(Vec3.Zero);
            var output = new MotionOutput();
            var delta = 1f / SampleRate;
            for (var frameIndex = 1; frameIndex < frames.Length; frameIndex++)
            {
                var selectedBefore = selectedSource.TimeLeft;
                var otherBefore = otherSource?.TimeLeft ?? 0f;
                pipeline.Tick(1, ref state, delta, ref output);
                frames[frameIndex] = new Frame(state.Position, Activity(selectedBefore, selectedSource.TimeLeft),
                    Activity(otherBefore, otherSource?.TimeLeft ?? 0f));
            }
            return frames;
        }

        private static SourceState Activity(float before, float after) => before <= 0f ? SourceState.Finished :
            after < before ? SourceState.Moving : SourceState.Paused;
    }
}

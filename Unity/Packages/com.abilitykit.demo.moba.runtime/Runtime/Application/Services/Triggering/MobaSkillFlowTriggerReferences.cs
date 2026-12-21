using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share.Config;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 从单个技能阶段读取触发器引用，区分配置可见与确认的执行入口。
    /// 阶段树的结构校验、遍历顺序和 Repeat 展开次数仍由调用方处理。
    /// </summary>
    internal static class MobaSkillFlowTriggerReferences
    {
        internal static bool UsesChildList(SkillPhaseType kind) => kind is SkillPhaseType.Sequence or SkillPhaseType.Parallel or SkillPhaseType.Race;

        internal static IEnumerable<Field> ReadPhase(SkillPhaseDTO phase, bool includeInactive = false)
        {
            var kind = (SkillPhaseType)phase.Type;
            var rulePlan = kind == SkillPhaseType.RulePlan;
            if ((rulePlan || includeInactive) && phase.RulePlan?.TriggerIds is { Length: > 0 } ruleIds)
                yield return new Field(nameof(SkillPhaseDTO.RulePlan), nameof(SkillRulePlanPhaseDTO.TriggerIds), ruleIds,
                    rulePlan ? MobaTriggerEntryKind.SkillRulePlan : MobaTriggerEntryKind.Unknown);

            var timeline = kind == SkillPhaseType.Timeline;
            if (timeline || includeInactive)
                foreach (var field in ReadTimeline(phase.Timeline, active: timeline)) yield return field;

            var window = kind == SkillPhaseType.Window ? MobaTriggerEntryKind.SkillWindow : MobaTriggerEntryKind.Unknown;
            if ((window != MobaTriggerEntryKind.Unknown || includeInactive) && phase.Window is { } config)
            {
                var tick = (SkillWindowKind)config.Kind == SkillWindowKind.Channel && config.ChannelIntervalMs > 0
                    ? window : MobaTriggerEntryKind.Unknown;
                if (config.OpenTriggerIds is { Length: > 0 } open)
                    yield return new Field(nameof(SkillPhaseDTO.Window), nameof(SkillWindowPhaseDTO.OpenTriggerIds), open, window);
                if (config.TickTriggerIds is { Length: > 0 } ticks)
                    yield return new Field(nameof(SkillPhaseDTO.Window), nameof(SkillWindowPhaseDTO.TickTriggerIds), ticks, tick);
                if (config.CloseTriggerIds is { Length: > 0 } close)
                    yield return new Field(nameof(SkillPhaseDTO.Window), nameof(SkillWindowPhaseDTO.CloseTriggerIds), close, window);
            }
        }

        internal static IEnumerable<Field> ReadTimeline(SkillTimelinePhaseDTO timeline, bool active = true)
        {
            if (timeline?.Events is not { } events) yield break;
            for (var index = 0; index < events.Length; index++)
            {
                if (events[index] is { } item)
                    yield return new Field(index, item, active && !item.RequestCastAction
                        ? MobaTriggerEntryKind.SkillTimeline : MobaTriggerEntryKind.Unknown);
            }
        }

        /// <summary>
        /// 列表引用或一条 Timeline 事件。保留空 ID 和施法请求供启动校验，不按入口类型过滤诊断。
        /// </summary>
        internal readonly struct Field
        {
            private readonly string _groupName;
            private readonly string _fieldName;
            internal readonly IReadOnlyList<int> Ids;
            internal readonly MobaTriggerEntryKind Entry;
            internal readonly SkillTimelineEventDTO TimelineEvent;
            internal readonly int TimelineIndex;

            internal Field(string groupName, string fieldName, IReadOnlyList<int> ids, MobaTriggerEntryKind entry)
            {
                _groupName = groupName;
                _fieldName = fieldName;
                Ids = ids;
                Entry = entry;
                TimelineEvent = null;
                TimelineIndex = -1;
            }

            internal Field(int index, SkillTimelineEventDTO item, MobaTriggerEntryKind entry)
            {
                _groupName = nameof(SkillPhaseDTO.Timeline);
                _fieldName = nameof(SkillTimelineEventDTO.EffectId);
                Ids = null;
                Entry = entry;
                TimelineEvent = item;
                TimelineIndex = index;
            }

            internal string OwnerPath(bool camelCase)
            {
                var group = Segment(_groupName, camelCase);
                return TimelineEvent == null ? group : $"{group}.{Segment(nameof(SkillTimelinePhaseDTO.Events), camelCase)}[{TimelineIndex}]";
            }

            internal string Path(bool camelCase) => OwnerPath(camelCase) + "." + Segment(_fieldName, camelCase);

            private static string Segment(string name, bool camelCase) => camelCase ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name;
        }
    }
}

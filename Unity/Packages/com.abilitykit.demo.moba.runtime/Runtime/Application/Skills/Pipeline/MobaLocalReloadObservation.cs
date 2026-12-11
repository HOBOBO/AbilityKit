#if UNITY_EDITOR
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 仅在本地调试宿主提交后监听对应库和 ID。记录正式入口消费，不把预热或查表当成验收结果。
    /// </summary>
    internal static class MobaLocalReloadObservation
    {
        private static readonly ConditionalWeakTable<TableDrivenMobaSkillPipelineLibrary, Entry> Skills = new();
        private static readonly ConditionalWeakTable<TriggerPlanJsonDatabase, Entry> Triggers = new();

        internal static void Watch(TableDrivenMobaSkillPipelineLibrary skills, HashSet<int> skillIds,
            TriggerPlanJsonDatabase triggers, HashSet<int> triggerIds)
        {
            Clear(skills, triggers);
            if (skillIds.Count != 0) Skills.Add(skills, new Entry(skillIds));
            if (triggerIds.Count != 0) Triggers.Add(triggers, new Entry(triggerIds));
        }

        internal static void Clear(TableDrivenMobaSkillPipelineLibrary skills, TriggerPlanJsonDatabase triggers)
        {
            Skills.Remove(skills);
            Triggers.Remove(triggers);
        }

        internal static void CastStarted(IMobaSkillPipelineLibrary library, int skillId)
        {
            if (library is TableDrivenMobaSkillPipelineLibrary table && Skills.TryGetValue(table, out var entry))
                entry.Mark(skillId);
        }

        internal static void TriggerEvaluated(TriggerPlanJsonDatabase database, int triggerId)
        {
            if (Triggers.TryGetValue(database, out var entry)) entry.Mark(triggerId);
        }

        internal static bool TryRead(TableDrivenMobaSkillPipelineLibrary skills, TriggerPlanJsonDatabase triggers, out string detail)
        {
            var watchingSkills = Skills.TryGetValue(skills, out var skill);
            var watchingTriggers = Triggers.TryGetValue(triggers, out var trigger);
            var skillId = skill?.First ?? 0;
            var triggerId = trigger?.First ?? 0;
            detail = null;
            if ((watchingSkills && skillId == 0) || (watchingTriggers && triggerId == 0) || (!watchingSkills && !watchingTriggers)) return false;
            detail = watchingSkills && watchingTriggers ? $"已实际开始新版技能 #{skillId}，并求值新版 Trigger #{triggerId}。" :
                watchingSkills ? $"已实际开始新版技能 #{skillId}。" : $"已实际求值新版 Trigger #{triggerId}。";
            Clear(skills, triggers);
            return true;
        }

        private sealed class Entry
        {
            private readonly HashSet<int> _ids;
            internal int First { get; private set; }
            internal Entry(HashSet<int> ids) => _ids = ids;
            internal void Mark(int id)
            {
                if (First == 0 && _ids.Contains(id)) First = id;
            }
        }
    }
}
#endif

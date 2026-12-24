using System.Collections.Generic;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Share.Effect;

namespace AbilityKit.Ability.Editor.Utilities
{
    internal static class TriggerAuthoringProjectDefaults
    {
        /// <summary>
        /// 创建 MOBA 事件的作者化补充。未声明载荷的条目由项目的订阅契约补全。
        /// </summary>
        public static List<TriggerEventDefinitionData> CreateMobaEventOverrides()
        {
            var events = new List<TriggerEventDefinitionData>
            {
                Prefix("skill.", "技能事件", "技能", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Prefix("buff.", "增益效果事件", "增益效果", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Prefix("area.", "区域事件", "区域", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Prefix("summon.", "召唤物事件", "召唤物", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Prefix("unit.", "单位事件", "单位", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Prefix("gameplay.", "玩法事件", "玩法", string.Empty, new List<TriggerPayloadFieldData>(), true, true),
                Prefix("presentation.", "表现事件", "表现", string.Empty, new List<TriggerPayloadFieldData>(), true, false),
                Exact("damage.attack.created", "攻击已创建", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.attack.before_calc", "伤害计算前", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.calc.begin", "开始伤害计算", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.calc.after_base", "基础伤害计算后", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.calc.after_mitigate", "伤害减免后", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.calc.after_shield", "护盾结算后", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.calc.final", "最终伤害", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.apply.before", "应用伤害前", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("damage.apply.after", "应用伤害后", "伤害", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("health.change.committed", "生命值已变化", "生命值", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("heal.apply.before", "应用治疗前", "治疗", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("heal.apply.after", "应用治疗后", "治疗", string.Empty, new List<TriggerPayloadFieldData>(), false, true)
                ,Exact("minion.base_damage", "Minion base damage", "Minion", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("structure.damaged", "Structure damaged", "Structure", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("structure.destroyed", "Structure destroyed", "Structure", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
                Exact("unit.die", "单位死亡", "单位", string.Empty, new List<TriggerPayloadFieldData>(), false, true),
            };
            AddExactEvents(events, new[]
            {
                "skill.precast.start", "skill.precast.complete", "skill.precast.fail", "skill.precast.interrupt",
                "skill.cast.start", "skill.cast.complete", "skill.cast.fail", "skill.cast.interrupt",
                "skill.basic_attack.launched"
            }, "技能", string.Empty, new List<TriggerPayloadFieldData>());
            AddExactEvents(events, new[]
            {
                "buff.apply", "buff.remove", "buff.interval", "buff.stack", "buff.refresh", "buff.tick",
                "buff.end", "buff.added", "buff.removed", "buff.stack_changed", "buff.effect_tick"
            }, "增益效果", string.Empty, new List<TriggerPayloadFieldData>());
            AddExactEvents(events, new[] { ProjectileTriggering.Events.Spawn, ProjectileTriggering.Events.Tick, ProjectileTriggering.Events.Exit },
                "投射物", string.Empty, new List<TriggerPayloadFieldData>());
            events.Add(Exact(ProjectileTriggering.Events.Hit, "投射物命中", "投射物", string.Empty, new List<TriggerPayloadFieldData>(), false, true));
            AddExactEvents(events, new[] { "area.spawn", "area.tick", "area.enter", "area.cross", "area.exit", "area.end" },
                "区域", string.Empty, new List<TriggerPayloadFieldData>());
            AddExactEvents(events, new[] { "summon.spawn", "summon.despawn", "summon.die" },
                "召唤物", string.Empty, new List<TriggerPayloadFieldData>());
            AddExactEvents(events, new[] { "unit.spawn", "unit.despawn", "unit.respawn" },
                "单位", string.Empty, new List<TriggerPayloadFieldData>());
            AddExactEvents(events, new[] { "gameplay.started", "gameplay.tick", "gameplay.time_expired", "gameplay.score_changed", "gameplay.ended" },
                "玩法", string.Empty, new List<TriggerPayloadFieldData>(), true);
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].Id.StartsWith("skill.", System.StringComparison.Ordinal))
                    events[i].AllowExternal = true;
            }
            return events;
        }

        private static void AddExactEvents(
            ICollection<TriggerEventDefinitionData> output,
            IEnumerable<string> ids,
            string category,
            string payloadType,
            List<TriggerPayloadFieldData> fields,
            bool allowExternal = false)
        {
            foreach (var id in ids)
            {
                output.Add(Exact(id, id, category, payloadType, new List<TriggerPayloadFieldData>(fields), allowExternal, true));
            }
        }

        public static List<TriggerGlobalBlackboardKeyData> CreateMobaBlackboardKeys()
        {
            return new List<TriggerGlobalBlackboardKeyData>
            {
                Key("skill.hitCount", "命中次数", TriggerValueType.Integer, "skill", true, true),
                Key("skill.decayFactor", "伤害衰减系数", TriggerValueType.Number, "skill", true, true)
            };
        }

        private static TriggerEventDefinitionData Exact(
            string id,
            string displayName,
            string category,
            string payloadType,
            List<TriggerPayloadFieldData> fields,
            bool allowExternal,
            bool deterministic)
        {
            return Event(id, TriggerEventMatchMode.Exact, displayName, category, payloadType, fields, allowExternal, deterministic);
        }

        private static TriggerEventDefinitionData Prefix(
            string id,
            string displayName,
            string category,
            string payloadType,
            List<TriggerPayloadFieldData> fields,
            bool allowExternal,
            bool deterministic)
        {
            return Event(id, TriggerEventMatchMode.Prefix, displayName, category, payloadType, fields, allowExternal, deterministic);
        }

        private static TriggerEventDefinitionData Event(
            string id,
            TriggerEventMatchMode matchMode,
            string displayName,
            string category,
            string payloadType,
            List<TriggerPayloadFieldData> fields,
            bool allowExternal,
            bool deterministic)
        {
            return new TriggerEventDefinitionData
            {
                Id = id,
                MatchMode = matchMode,
                DisplayName = displayName,
                Category = category,
                PayloadType = payloadType,
                PayloadFields = fields,
                AllowExternal = allowExternal,
                Deterministic = deterministic
            };
        }

        private static TriggerGlobalBlackboardKeyData Key(
            string key,
            string displayName,
            TriggerValueType type,
            string domain,
            bool canRead,
            bool canWrite)
        {
            return new TriggerGlobalBlackboardKeyData
            {
                Key = key,
                DisplayName = displayName,
                Type = type,
                Domain = domain,
                CanRead = canRead,
                CanWrite = canWrite,
                DefaultValue = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = type }
            };
        }


    }
}

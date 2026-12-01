using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Share;

namespace AbilityKit.Game.Flow
{
    internal sealed class BattleHudSkillButtonTemplateResolver
    {
        private readonly BattleHudSkillButtonTemplateConfigLookup _templates;
        private readonly BattleHudPlayerLoadoutResolver _loadouts;

        public BattleHudSkillButtonTemplateResolver(BattleViewResourceProvider resources = null)
            : this(
                new BattleHudSkillButtonTemplateConfigLookup(resources),
                new BattleHudPlayerLoadoutResolver())
        {
        }

        internal BattleHudSkillButtonTemplateResolver(
            BattleHudSkillButtonTemplateConfigLookup templates,
            BattleHudPlayerLoadoutResolver loadouts)
        {
            _templates = templates ?? new BattleHudSkillButtonTemplateConfigLookup();
            _loadouts = loadouts ?? new BattleHudPlayerLoadoutResolver();
        }

        public bool TryFindLoadout(
            BattleEnterGameSnapshot res,
            string playerId,
            out BattlePlayerLoadout loadout)
        {
            return _loadouts.TryFind(res, playerId, out loadout);
        }

        public int ResolveSkillButtonCount(in BattlePlayerLoadout loadout) => ResolveSlots(loadout).Count;

        public IReadOnlyList<int> ResolveSlots(in BattlePlayerLoadout loadout)
        {
            var activeCount = loadout.SkillIds != null ? loadout.SkillIds.Length : 0;
            var slots = new List<int>();
            for (var index = 0; index < activeCount; index++)
                if (loadout.SkillIds[index] > 0) slots.Add(index + 1);
            if (loadout.BasicAttackSkillId > 0) slots.Add(activeCount + 1);
            var extra = _templates.GetAdditionalSkillSlots(loadout.HeroId);
            for (var index = 0; index + 1 < extra.Count; index += 2)
                if (extra[index] > activeCount && extra[index + 1] > 0 && !slots.Contains(extra[index])) slots.Add(extra[index]);
            slots.Sort();
            return slots;
        }

        public bool TryResolveSkill(
            in BattlePlayerLoadout loadout,
            int slot,
            out SkillMO skill,
            out SkillButtonTemplateMO template,
            out BattleHudSkillPresentationSpec spec)
        {
            skill = null;
            template = null;
            spec = default;
            if (slot <= 0) return false;

            if (!TryResolveSkillId(loadout, slot, out var skillId)) return false;
            return TryResolveSkill(skillId, out skill, out template, out spec);
        }

        public bool TryResolveSkill(int skillId, out SkillMO skill,
            out SkillButtonTemplateMO template, out BattleHudSkillPresentationSpec spec,
            IReadOnlyDictionary<int, int> skillLevels = null)
        {
            return _templates.TryResolve(skillId, out skill, out template, out spec, skillLevels);
        }

        public bool TryResolveBasicAttackRange(int skillId, IReadOnlyDictionary<int, int> skillLevels, out float range)
            => _templates.TryResolveBasicAttackRange(skillId, skillLevels, out range);

        public bool TryResolveSkillId(in BattlePlayerLoadout loadout, int slot, out int skillId)
        {
            skillId = 0;
            if (slot <= 0) return false;

            var skills = loadout.SkillIds;
            var activeCount = skills != null ? skills.Length : 0;
            if (slot <= activeCount)
            {
                skillId = skills[slot - 1];
                return skillId > 0;
            }

            if (slot == activeCount + 1 && loadout.BasicAttackSkillId > 0)
            {
                skillId = loadout.BasicAttackSkillId;
                return true;
            }

            var extra = _templates.GetAdditionalSkillSlots(loadout.HeroId);
            for (var index = 0; index + 1 < extra.Count; index += 2)
                if (extra[index] == slot)
                {
                    skillId = extra[index + 1];
                    return skillId > 0;
                }
            return false;
        }
    }
}

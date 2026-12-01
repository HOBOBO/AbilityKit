using System;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 在场景布置阶段校验并设置已装配技能的初始等级，供预览和无头断言共用。
    /// </summary>
    public static class MobaBattleScenarioSkillSetup
    {
        /// <summary>
        /// 按真实槽号查找技能；只在正式配置支持指定等级时写入，不触发升级事件。
        /// </summary>
        public static void Apply(MobaConfigDatabase configs, MobaActorRegistry registry,
            int actorId, string actorAlias, int slot, int level)
        {
            var location = $"角色={actorAlias}，槽位={slot}，等级={level}";
            if (!registry.TryGet(actorId, out var actor) || actor == null || !actor.hasSkillLoadout)
                throw new InvalidOperationException($"初始技能等级设置失败：角色没有技能装配（{location}）。");

            var skill = SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slot);
            if (skill == null || skill.SkillId <= 0)
                throw new InvalidOperationException($"初始技能等级设置失败：技能槽位不存在（{location}）。");
            if (level <= 0)
                throw new InvalidOperationException($"初始技能等级设置失败：等级必须大于零（{location}）。");
            if (!ResolvedSkillCastConfiguration.TryResolve(configs, skill.SkillId, level, out var resolved, out var error))
                throw new InvalidOperationException($"初始技能等级设置失败（{location}）：{error}");
            if (level != 1 && !resolved.HasLevelConfiguration)
                throw new InvalidOperationException($"初始技能等级设置失败：无等级表的技能仅支持一级（{location}）。");

            skill.Level = level;
        }
    }
}

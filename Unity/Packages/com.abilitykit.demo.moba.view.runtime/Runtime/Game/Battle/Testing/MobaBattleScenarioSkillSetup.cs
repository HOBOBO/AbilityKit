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
            if (!registry.TryGet(actorId, out var actor) || actor == null)
                throw new InvalidOperationException($"初始技能等级设置失败：角色不存在（角色={actorAlias}）。");
            MobaGmActorOperations.SetInitialSkillLevel(configs, actor, slot, level);
        }
    }
}

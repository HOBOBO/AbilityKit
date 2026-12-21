namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum CancelSkillMode
    {
        [MobaPlanActionOption("自动")]
        Auto = 0,
        [MobaPlanActionOption("全部")]
        All = 1,
        [MobaPlanActionOption("技能槽位")]
        Slot = 2,
        [MobaPlanActionOption("技能 ID")]
        SkillId = 3,
    }

    /// <summary>
    /// 取消技能动作的强类型参数及作者化声明。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.CancelSkill,
        AuthoringDisplayName = "取消技能", AuthoringCategory = "Action/Skill")]
    public readonly struct CancelSkillArgs
    {
        public readonly CancelSkillMode Mode;
        public readonly int SkillId;
        public readonly int SkillSlot;
        public readonly bool RemoveAll;
        public readonly MobaActionTargetRequest TargetRequest;

        public CancelSkillArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)CancelSkillMode.Auto, false, "mode", "cancel_mode", "cancelmode", ValidateEnum = false, AuthoringOptionEnum = typeof(CancelSkillMode))] CancelSkillMode mode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_id", "skillid", "id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId)] int skillId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_slot", "skillslot", "slot")] int skillSlot,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "remove_all", "removeall", "all")] bool removeAll,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            Mode = mode;
            SkillId = skillId;
            SkillSlot = skillSlot;
            RemoveAll = removeAll;
            TargetRequest = targetRequest;
        }
    }
}

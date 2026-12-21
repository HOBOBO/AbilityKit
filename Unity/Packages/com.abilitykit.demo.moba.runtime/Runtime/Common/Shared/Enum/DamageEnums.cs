namespace AbilityKit.Demo.Moba
{
    /// <summary>
    /// 浼ゅ绫诲瀷鏋氫妇
    /// </summary>
    public enum DamageType : byte
    {
        [Services.Triggering.PlanActions.MobaPlanActionOption("无")]
        None = 0,
        [Services.Triggering.PlanActions.MobaPlanActionOption("物理")]
        Physical = 1,
        [Services.Triggering.PlanActions.MobaPlanActionOption("魔法")]
        Magic = 2,
        [Services.Triggering.PlanActions.MobaPlanActionOption("真实")]
        True = 4,
    }

    /// <summary>
    /// 鏆村嚮绫诲瀷鏋氫妇
    /// </summary>
    public enum CritType : byte
    {
        None = 0,
        Critical = 1,
    }

    /// <summary>
    /// 浼ゅ鍘熷洜绫诲瀷鏋氫妇
    /// </summary>
    public enum DamageReasonKind : byte
    {
        [Services.Triggering.PlanActions.MobaPlanActionOption("无")]
        None = 0,
        [Services.Triggering.PlanActions.MobaPlanActionOption("技能")]
        Skill = 1,
        [Services.Triggering.PlanActions.MobaPlanActionOption("普通攻击")]
        BasicAttack = 2,
        [Services.Triggering.PlanActions.MobaPlanActionOption("增益效果")]
        Buff = 3,
        [Services.Triggering.PlanActions.MobaPlanActionOption("道具")]
        Item = 4,
        [Services.Triggering.PlanActions.MobaPlanActionOption("环境")]
        Environment = 5,
    }

    /// <summary>
    /// 浼ゅ鍏紡绫诲瀷鏋氫妇
    /// </summary>
    public enum DamageFormulaKind : byte
    {
        None = 0,
        Standard = 1,
    }
}

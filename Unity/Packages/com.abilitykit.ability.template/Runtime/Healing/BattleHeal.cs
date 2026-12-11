namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 固定步内实际提交的治疗；不包含满血、死亡或移除导致的空结算。
    /// </summary>
    public readonly struct BattleHeal
    {
        internal BattleHeal(uint sourceId, uint targetId, int skillId, int amount, int healthAfter) =>
            (SourceId, TargetId, SkillId, Amount, HealthAfter) = (sourceId, targetId, skillId, amount, healthAfter);

        /// <summary>
        /// 受理时记录的施法来源，提交时可能已离场。
        /// </summary>
        public uint SourceId { get; }

        /// <summary>
        /// 恢复生命的目标角色。
        /// </summary>
        public uint TargetId { get; }

        /// <summary>
        /// 产生治疗的技能主键。
        /// </summary>
        public int SkillId { get; }

        /// <summary>
        /// 实际恢复的生命值，不计超额治疗。
        /// </summary>
        public int Amount { get; }

        /// <summary>
        /// 该次治疗提交后的当前生命值。
        /// </summary>
        public int HealthAfter { get; }
    }
}

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 固定步内已经提交的弹体或直击伤害，不包含未命中、过期或零伤害。
    /// </summary>
    public readonly struct BattleHit
    {
        internal BattleHit(uint sourceId, uint targetId, int skillId, int damage, int remainingHealth) =>
            (SourceId, TargetId, SkillId, Damage, RemainingHealth) = (sourceId, targetId, skillId, damage, remainingHealth);

        /// <summary>
        /// 施法受理时捕获的来源；提交时来源可能已移除。
        /// </summary>
        public uint SourceId { get; }

        /// <summary>
        /// 本次承受伤害的角色。
        /// </summary>
        public uint TargetId { get; }

        /// <summary>
        /// 产生本次命中的技能主键。
        /// </summary>
        public int SkillId { get; }

        /// <summary>
        /// 实际扣除生命值，不含超过剩余生命的部分。
        /// </summary>
        public int Damage { get; }

        /// <summary>
        /// 本次结算后的剩余生命值。
        /// </summary>
        public int RemainingHealth { get; }
    }
}

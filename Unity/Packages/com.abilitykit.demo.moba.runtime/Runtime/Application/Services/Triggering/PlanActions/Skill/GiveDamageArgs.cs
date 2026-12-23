using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum DamageAttributeSourceKind
    {
        [MobaPlanActionOption("归属实体")]
        AttributionActor = 0,
        [MobaPlanActionOption("触发器所有者")]
        SkillCaster = 1,
    }

    /// <summary>
    /// give_damage Action 的强类型参数。
    /// </summary>
    [MobaPlanActionTraceCandidate(MobaExecutionKind.DamageAttack, "reason_param")]
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.GiveDamage,
        AuthoringDisplayName = "造成伤害", AuthoringCategory = "Action/Combat", AdditionalValidation = true,
        AuthoringDisplayAfter = "damage_value", AuthoringDisplayFields = new[] { "source_attack_ratio", "damage_value_skill_level_parameter",
            "damage_value_ref", "damage_value_ref_skill_level_parameter", "target_missing_hp_ratio_coefficient", "target_max_hp_ratio_coefficient",
            "target_max_hp_ratio_skill_level_parameter", "target_missing_hp_ratio_skill_level_parameter", "target_missing_hp_bonus_min", "target_missing_hp_bonus_max",
            "target_missing_hp_damage_scale_coefficient", "target_missing_hp_damage_scale_max_bonus", "projectile_impact_kill_bonus", "damage_scale", "damage_scale_skill_level_parameter",
            "damage_min", "damage_max", "damage_type", "reason_kind", "reason_param", "attribute_source", "magnitude", "target" })]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.CoPresence,
        new[] { "target_missing_hp_damage_scale_coefficient" }, new[] { "target_missing_hp_damage_scale_max_bonus" },
        "missing HP damage scale requires both coefficient and max bonus")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Dependency,
        new[] { "damage_value_ref_skill_level_parameter" }, new[] { "damage_value_ref" },
        "damage_value_ref_skill_level_parameter requires damage_value_ref")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Dependency,
        new[] { "target_missing_hp_bonus_min", "target_missing_hp_bonus_max" },
        new[] { "target_missing_hp_ratio_coefficient", "target_missing_hp_ratio_skill_level_parameter" },
        "target missing HP bonus limits require a target missing HP ratio coefficient")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion,
        new[] { "target_missing_hp_ratio_skill_level_parameter" }, new[] { "target_missing_hp_ratio_coefficient" },
        "target missing HP coefficient must use either a fixed coefficient or a skill level parameter")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion,
        new[] { "damage_scale_skill_level_parameter" }, new[] { "damage_scale" },
        "damage scale must use either a fixed value or a skill level parameter")]
    public readonly struct GiveDamageArgs
    {
        /// <summary>
        /// 伤害数值。
        /// </summary>
        public readonly float DamageValue;

        /// <summary>
        /// 伤害原因参数，对应 DamageReasonKind。
        /// </summary>
        public readonly int ReasonParam;

        /// <summary>
        /// 伤害类型，如物理或法术。
        /// </summary>
        public readonly DamageType DamageType;

        /// <summary>
        /// 来源角色攻击属性加成。物理伤害读取物攻，法术伤害读取法攻。
        /// </summary>
        public readonly float SourceAttackRatio;

        /// <summary>
        /// 伤害公式读取攻击属性的角色来源，不改变伤害归因角色。
        /// </summary>
        public readonly DamageAttributeSourceKind AttributeSource;

        public readonly MobaActionTargetRequest TargetRequest;

        /// <summary>
        /// 伤害来源类型。默认由技能配置造成技能伤害，普攻配置可显式标记为 BasicAttack。
        /// </summary>
        public readonly DamageReasonKind ReasonKind;
        public readonly MobaEffectMagnitudeSpec Magnitude;
        public readonly int MaxTargetHits;
        public readonly int TargetHitCountKeyBase;
        public readonly NumericValueRef DamageValueRef;
        public readonly bool HasDamageValueRef;
        public readonly string DamageValueSkillLevelParameter;
        public readonly string DamageValueRefSkillLevelParameter;
        public readonly float TargetMissingHpRatioCoefficient;
        public readonly string TargetMissingHpRatioSkillLevelParameter;
        public readonly float TargetMissingHpBonusMin;
        public readonly float TargetMissingHpBonusMax;
        public readonly float TargetMissingHpDamageScaleCoefficient;
        public readonly float TargetMissingHpDamageScaleMaxBonus;
        public readonly float ProjectileImpactKillBonus;
        public readonly float DamageScale;
        public readonly string DamageScaleSkillLevelParameter;
        public readonly float DamageMin;
        public readonly float DamageMax;
        public readonly bool HasTargetMissingHpBonusMin;
        public readonly bool HasTargetMissingHpBonusMax;
        public readonly bool HasDamageMin;
        public readonly bool HasDamageMax;
        public readonly float TargetMaxHpRatioCoefficient;
        public readonly string TargetMaxHpRatioSkillLevelParameter;

        public GiveDamageArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "damage_value", "value", "damagevalue", AuthoringRequiredGroup = "damage_amount")] float damageValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reason_param", "reasonparam")] int reasonParam,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageType.Physical, false, "damage_type", "damagetype", ValidateEnum = false, AuthoringOptionEnum = typeof(DamageType))] DamageType damageType = DamageType.Physical,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] MobaActionTargetRequest targetRequest = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "source_attack_ratio", "sourceattackratio", "attack_ratio", "attackratio", AuthoringRequiredGroup = "damage_amount")] float sourceAttackRatio = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageReasonKind.Skill, false, "reason_kind", "reasonkind", ValidateEnum = false, AuthoringOptionEnum = typeof(DamageReasonKind))] DamageReasonKind reasonKind = DamageReasonKind.Skill,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageAttributeSourceKind.AttributionActor, false, "attribute_source", "attributesource", "attribute_source_kind", "attributesourcekind", ValidateEnum = false, AuthoringOptionEnum = typeof(DamageAttributeSourceKind))] DamageAttributeSourceKind attributeSource = DamageAttributeSourceKind.AttributionActor,
            [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude", MagnitudeFallback = "damage_value", AuthoringRequiredGroup = "damage_amount")] MobaEffectMagnitudeSpec magnitude = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "max_target_hits", "maxtargethits", "target_hit_limit", "targethitlimit", AuthoringHidden = true)] int maxTargetHits = 0,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 1200000, false, "target_hit_count_key_base", "targethitcountkeybase", AuthoringHidden = true)] int targetHitCountKeyBase = 1200000,
            [MobaPlanActionArg(MobaPlanActionArgKind.NumericReference, 0, false, "damage_value_ref", "damagevalueref")] NumericValueRef damageValueRef = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.Presence, 0, false, "damage_value_ref")] bool hasDamageValueRef = false,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "damage_value_skill_level_parameter", "damagevalueskilllevelparameter", AuthoringRequiredGroup = "damage_amount", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] string damageValueSkillLevelParameter = null,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "damage_value_ref_skill_level_parameter", "damagevaluerefskilllevelparameter", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] string damageValueRefSkillLevelParameter = null,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_missing_hp_ratio_coefficient", "targetmissinghpratiocoefficient", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] float targetMissingHpRatioCoefficient = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "target_missing_hp_ratio_skill_level_parameter", "targetmissinghpratioskilllevelparameter", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] string targetMissingHpRatioSkillLevelParameter = null,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_missing_hp_bonus_min", "targetmissinghpbonusmin", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] float targetMissingHpBonusMin = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_missing_hp_bonus_max", "targetmissinghpbonusmax", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] float targetMissingHpBonusMax = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "damage_scale", "damagescale", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] float damageScale = 1f,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "damage_scale_skill_level_parameter", "damagescaleskilllevelparameter", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] string damageScaleSkillLevelParameter = null,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "damage_min", "damagemin", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] float damageMin = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "damage_max", "damagemax", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] float damageMax = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Presence, 0, false, "target_missing_hp_bonus_min")] bool hasTargetMissingHpBonusMin = false,
            [MobaPlanActionArg(MobaPlanActionArgKind.Presence, 0, false, "target_missing_hp_bonus_max")] bool hasTargetMissingHpBonusMax = false,
            [MobaPlanActionArg(MobaPlanActionArgKind.Presence, 0, false, "damage_min")] bool hasDamageMin = false,
            [MobaPlanActionArg(MobaPlanActionArgKind.Presence, 0, false, "damage_max")] bool hasDamageMax = false,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_max_hp_ratio_coefficient", ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)] float targetMaxHpRatioCoefficient = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "target_max_hp_ratio_skill_level_parameter", ConstantPolicy = MobaPlanActionConstantPolicy.ValidateExactAliases)] string targetMaxHpRatioSkillLevelParameter = null,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_missing_hp_damage_scale_coefficient", ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)] float targetMissingHpDamageScaleCoefficient = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_missing_hp_damage_scale_max_bonus", ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)] float targetMissingHpDamageScaleMaxBonus = 0f,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "projectile_impact_kill_bonus", ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)] float projectileImpactKillBonus = 0f)
        {
            TargetMissingHpDamageScaleCoefficient = targetMissingHpDamageScaleCoefficient;
            TargetMissingHpDamageScaleMaxBonus = targetMissingHpDamageScaleMaxBonus;
            ProjectileImpactKillBonus = projectileImpactKillBonus;
            DamageValue = damageValue;
            ReasonParam = reasonParam;
            DamageType = damageType;
            SourceAttackRatio = sourceAttackRatio;
            AttributeSource = attributeSource;
            TargetRequest = targetRequest;
            ReasonKind = reasonKind;
            Magnitude = magnitude;
            MaxTargetHits = maxTargetHits;
            TargetHitCountKeyBase = targetHitCountKeyBase;
            DamageValueRef = damageValueRef;
            HasDamageValueRef = hasDamageValueRef;
            DamageValueSkillLevelParameter = damageValueSkillLevelParameter;
            DamageValueRefSkillLevelParameter = damageValueRefSkillLevelParameter;
            TargetMissingHpRatioCoefficient = targetMissingHpRatioCoefficient;
            TargetMissingHpRatioSkillLevelParameter = targetMissingHpRatioSkillLevelParameter;
            TargetMissingHpBonusMin = targetMissingHpBonusMin;
            TargetMissingHpBonusMax = targetMissingHpBonusMax;
            DamageScale = damageScale;
            DamageScaleSkillLevelParameter = damageScaleSkillLevelParameter;
            DamageMin = damageMin;
            DamageMax = damageMax;
            HasTargetMissingHpBonusMin = hasTargetMissingHpBonusMin;
            HasTargetMissingHpBonusMax = hasTargetMissingHpBonusMax;
            HasDamageMin = hasDamageMin;
            HasDamageMax = hasDamageMax;
            TargetMaxHpRatioCoefficient = targetMaxHpRatioCoefficient;
            TargetMaxHpRatioSkillLevelParameter = targetMaxHpRatioSkillLevelParameter;
        }

        public static GiveDamageArgs Default => new GiveDamageArgs(0f, 0, DamageType.Physical, MobaActionTargetRequest.ContextTarget());
    }
}

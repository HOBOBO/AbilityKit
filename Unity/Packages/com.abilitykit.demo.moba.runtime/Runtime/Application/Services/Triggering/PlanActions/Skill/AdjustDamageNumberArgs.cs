using AbilityKit.Demo.Moba.Services.Combat.Magnitude;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum DamageNumberSlot
    {
        BaseDamage = 0,
        DamageRate = 1,
        FlatBonus = 2,
        FinalDamage = 3,
    }

    [GenerateMobaPlanActionSchema("adjust_damage_number", AuthoringDisplayName = "调整伤害数值", AuthoringCategory = "Action/Combat",
        AuthoringDisplayAfter = "target_missing_hp_ratio_coefficient", AuthoringDisplayFields = new[] { "number_slot", "op", "source_id", "reason_kind", "reason_param", "require_skill_runtime", "skip_first_hit", "target_hit_count_key_base" },
        MagnitudeAlternativeFields = new[] { "value", "repeat_target_decay_factor", "target_missing_hp_ratio_coefficient" },
        MagnitudeConflictError = "adjust_damage_number magnitude inputs cannot be combined with value, repeat decay or missing-health inputs.",
        MagnitudeMissingError = "adjust_damage_number requires value, repeat_target_decay_factor, or target_missing_hp_ratio_coefficient.")]
    public readonly struct AdjustDamageNumberArgs
    {
        public readonly DamageNumberSlot NumberSlot;
        public readonly CombatNumberModifierOp Op;
        public readonly float Value;
        public readonly int SourceId;
        public readonly DamageReasonKind ReasonKind;
        public readonly int ReasonParam;
        public readonly bool RequireSkillRuntime;
        public readonly bool SkipFirstHit;
        public readonly float RepeatTargetDecayFactor;
        public readonly int TargetHitCountKeyBase;
        public readonly float TargetMissingHpRatioCoefficient;
        public readonly MobaEffectMagnitudeSpec Magnitude;

        public AdjustDamageNumberArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageNumberSlot.BaseDamage, false, "number_slot", "numberslot", "slot", ValidateEnum = false, AuthoringNumericEnum = true)] DamageNumberSlot numberSlot,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)CombatNumberModifierOp.Mul, false, "op", "modifier_op", "modifierop", ValidateEnum = false, AuthoringNumericEnum = true)] CombatNumberModifierOp op,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "value", "modifier_value", "modifiervalue", AuthoringRequiredGroup = "damage_modifier")] float value,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "source_id", "sourceid")] int sourceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageReasonKind.None, false, "reason_kind", "reasonkind", ValidateEnum = false, AuthoringOptionEnum = typeof(DamageReasonKind))] DamageReasonKind reasonKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reason_param", "reasonparam")] int reasonParam,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "require_skill_runtime", "requireskillruntime")] bool requireSkillRuntime,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "skip_first_hit", "skipfirsthit")] bool skipFirstHit,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "repeat_target_decay_factor", "repeattargetdecayfactor", "decay_factor", "decayfactor", AuthoringRequiredGroup = "damage_modifier")] float repeatTargetDecayFactor,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 1200000, false, "target_hit_count_key_base", "targethitcountkeybase")] int targetHitCountKeyBase,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "target_missing_hp_ratio_coefficient", "targetmissinghpratiocoefficient", "missing_hp_ratio_coefficient", "missinghpratiocoefficient", AuthoringRequiredGroup = "damage_modifier")] float targetMissingHpRatioCoefficient,
            [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude", AuthoringRequiredGroup = "damage_modifier")] MobaEffectMagnitudeSpec magnitude = default)
        {
            NumberSlot = numberSlot;
            Op = op;
            Value = value;
            SourceId = sourceId;
            ReasonKind = reasonKind;
            ReasonParam = reasonParam;
            RequireSkillRuntime = requireSkillRuntime;
            SkipFirstHit = skipFirstHit;
            RepeatTargetDecayFactor = repeatTargetDecayFactor;
            TargetHitCountKeyBase = targetHitCountKeyBase;
            TargetMissingHpRatioCoefficient = targetMissingHpRatioCoefficient;
            Magnitude = magnitude;
        }
    }
}

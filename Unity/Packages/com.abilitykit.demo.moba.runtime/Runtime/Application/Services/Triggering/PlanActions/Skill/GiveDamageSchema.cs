using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Plan;


namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// give_damage Action 的强类型参数 Schema。
    /// </summary>
    public sealed partial class GiveDamageSchema
    {
        /// <summary>
        /// 校验伤害公式、数值边界及复合来源约束，基础存在性关系由声明生成。
        /// </summary>
        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            if (HasAny(args, ArgumentAliases.projectileImpactKillBonus) &&
                (!TryReadConstantNumber(args, out var killBonus, ArgumentAliases.projectileImpactKillBonus) ||
                 double.IsNaN(killBonus) || double.IsInfinity(killBonus) || killBonus < 0d || killBonus > 1d))
            { error = "projectile_impact_kill_bonus must be a constant in the range [0, 1]"; return false; }
            foreach (var aliases in new[] { ArgumentAliases.targetMissingHpDamageScaleCoefficient, ArgumentAliases.targetMissingHpDamageScaleMaxBonus })
                if (HasAny(args, aliases) && (!TryReadConstantNumber(args, out var value, aliases) ||
                    double.IsNaN(value) || double.IsInfinity(value) || value < 0))
                { error = aliases[0] + " must be a finite non-negative constant"; return false; }
            if (HasAny(args, ArgumentAliases.targetMaxHpRatioCoefficient))
            {
                if (HasAny(args, ArgumentAliases.targetMaxHpRatioSkillLevelParameter) ||
                    !TryReadConstantNumber(args, out var ratio, ArgumentAliases.targetMaxHpRatioCoefficient) ||
                    double.IsNaN(ratio) || double.IsInfinity(ratio) || ratio < 0)
                { error = "target max HP coefficient must use one non-negative constant or skill level parameter"; return false; }
            }
            if (HasAny(args, ArgumentAliases.damageValueRef)
                && !RequireNumericValue(args, "damage_value_ref", out error, ArgumentAliases.damageValueRef))
                return false;
            if (HasAny(args, ArgumentAliases.damageValueSkillLevelParameter)
                && (MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args)
                    || HasAny(args, ArgumentAliases.damageValue)))
            {
                error = "damage value must use either a fixed value, a skill level parameter, or magnitude_*";
                return false;
            }
            if (HasAny(args, ArgumentAliases.targetMissingHpBonusMin)
                && HasAny(args, ArgumentAliases.targetMissingHpBonusMax)
                && TryReadConstantNumber(args, out var missingMin, ArgumentAliases.targetMissingHpBonusMin)
                && TryReadConstantNumber(args, out var missingMax, ArgumentAliases.targetMissingHpBonusMax)
                && missingMax < missingMin)
            {
                error = "target_missing_hp_bonus_max must be greater than or equal to target_missing_hp_bonus_min";
                return false;
            }
            if ((HasAny(args, ArgumentAliases.targetMissingHpBonusMin)
                 && TryReadConstantNumber(args, out var missingBonusMin, ArgumentAliases.targetMissingHpBonusMin)
                 && missingBonusMin < 0d)
                || (HasAny(args, ArgumentAliases.targetMissingHpBonusMax)
                    && TryReadConstantNumber(args, out var missingBonusMax, ArgumentAliases.targetMissingHpBonusMax)
                    && missingBonusMax < 0d))
            {
                error = "target missing HP bonus limits must be non-negative";
                return false;
            }
            if (HasAny(args, ArgumentAliases.damageMax)
                && TryReadConstantNumber(args, out var damageMax, ArgumentAliases.damageMax)
                && ((HasAny(args, ArgumentAliases.damageMin)
                     && TryReadConstantNumber(args, out var damageMin, ArgumentAliases.damageMin)
                     && damageMax < damageMin)
                    || damageMax < 0d))
            {
                error = "damage_max must be non-negative and greater than or equal to damage_min";
                return false;
            }
            if (HasAny(args, ArgumentAliases.damageMin)
                && TryReadConstantNumber(args, out var damageMinValue, ArgumentAliases.damageMin)
                && damageMinValue < 0d)
            {
                error = "damage_min must be non-negative";
                return false;
            }
            if (HasAny(args, ArgumentAliases.targetMissingHpRatioCoefficient)
                && TryReadConstantNumber(args, out var missingCoefficient, ArgumentAliases.targetMissingHpRatioCoefficient)
                && missingCoefficient < 0d)
            {
                error = "target missing HP ratio coefficient must be non-negative";
                return false;
            }
            if (HasAny(args, ArgumentAliases.damageScale)
                && TryReadConstantNumber(args, out var damageScale, ArgumentAliases.damageScale)
                && damageScale < 0d)
            {
                error = "damage_scale must be non-negative";
                return false;
            }
            if (HasAny(args, ArgumentAliases.damageValueRef) && MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args))
            {
                error = "damage_value_ref cannot be combined with magnitude_*";
                return false;
            }
            if (MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args)) { error = null; return true; }
            if (HasAny(args, ArgumentAliases.targetMissingHpRatioSkillLevelParameter)
                || HasAny(args, ArgumentAliases.targetMissingHpRatioCoefficient))
            {
                error = null;
                return true;
            }
            return RequireAny(args, "damage_value/source_attack_ratio/damage_value_ref/damage_value_skill_level_parameter", out error,
                CombineAliases(ArgumentAliases.damageValue, ArgumentAliases.sourceAttackRatio, ArgumentAliases.damageValueRef, ArgumentAliases.damageValueSkillLevelParameter));
        }

    }
}

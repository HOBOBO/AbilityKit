using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services
{
    public sealed class MobaBattleConfigReferenceValidator : IMobaRuntimeValidator
    {
        private const string Source = "battle.config.references";
        private const int DefaultSkillReleaseTriggerId = 900101011;
        private const int DefaultSkillCommitTriggerId = 900101012;
        private const int MaxExpandedSkillFlowPhaseCount = 512;

        public string Name => Source;

        public void Validate(in MobaRuntimeValidationContext context, MobaRuntimeValidationReport report)
        {
            if (report == null) return;

            if (!context.TryResolve<MobaConfigDatabase>(out var config) || config == null)
            {
                report.Error(Source, "config.database", "MobaConfigDatabase is not resolved; battle config references cannot be validated.");
                return;
            }

            context.TryResolve<TriggerPlanJsonDatabase>(out var triggers);
            context.TryResolve<MobaEventSubscriptionRegistry>(out var eventRegistry);

            ValidateBattleAttributeTemplates(config, report);
            ValidateSkills(config, triggers, eventRegistry, report);
            ValidateSkillButtonTemplates(config, report);
            ValidatePassiveSkills(config, triggers, report);
            ValidateBuffs(config, triggers, report);
            ValidateContinuousProcesses(config, triggers, report);
            ValidateCharacters(config, report);
            ValidateProjectiles(config, triggers, report);
            ValidateProjectileLaunchers(config, report);
            ValidateSummons(config, report);
            ValidateSummonAttributeInherits(config, report);
            ValidateAreas(config, triggers, report);
            ValidateSpawnAreaEffectiveTimings(
                triggers,
                id => config.TryGetAoe(id, out var area) ? area : null,
                report);
            ValidateGameplay(config, triggers, report);
            ValidateContinuousTagTemplates(config, report);
        }

        private static void ValidateBattleAttributeTemplates(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var template in All<BattleAttributeTemplateMO>(config))
            {
                if (template == null) continue;
                var path = $"battleAttributeTemplate.{template.Id}";

                if (template.Hp < 0)
                {
                    report.Warning(Source, path + ".hp", "battle attribute template hp is negative.", template.Id.ToString());
                }

                if (template.MaxHp < 0)
                {
                    report.Warning(Source, path + ".maxHp", "battle attribute template max hp is negative.", template.Id.ToString());
                }

                if (template.MaxHp > 0 && template.Hp > template.MaxHp)
                {
                    report.Warning(Source, path + ".hp", "battle attribute template hp exceeds max hp.", template.Id.ToString());
                }

                RequiredRef(Ref<SkillMO>(config.TryGetSkill), template.BasicAttackSkillId, report, path + ".basicAttackSkillId", "basic attack skill", template.Id);
                if (template.BasicAttackSkillId > 0 &&
                    config.TryGetSkill(template.BasicAttackSkillId, out var basicAttack) &&
                    basicAttack != null &&
                    basicAttack.SkillType != SkillType.NormalAttack)
                {
                    report.Error(Source, path + ".basicAttackSkillId", "configured basic attack skill is not a normal attack.", template.BasicAttackSkillId.ToString());
                }

                ValidateRefs(Ref<SkillMO>(config.TryGetSkill), template.ActiveSkills, report, path + ".activeSkills", "skill", template.Id);
                ValidateRefs(Ref<PassiveSkillMO>(config.TryGetPassiveSkill), template.PassiveSkills, report, path + ".passiveSkills", "passive skill", template.Id);

                if (template.MaxMana <= 0 && HasPositiveSkillCost(config, template.ActiveSkills))
                {
                    report.Error(
                        Source,
                        path + ".maxMana",
                        "battle attribute template has positive-cost active skills but no mana capacity.",
                        template.Id.ToString(),
                        code: "moba.skill.contract.attribute_template_missing_mana",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: template.Id);
                }
            }
        }

        private static bool HasPositiveSkillCost(MobaConfigDatabase config, IReadOnlyList<int> skillIds)
        {
            if (config == null || skillIds == null || skillIds.Count == 0) return false;

            for (var i = 0; i < skillIds.Count; i++)
            {
                if (!config.TryGetSkill(skillIds[i], out var skill) || skill == null || skill.LevelTableId <= 0) continue;
                if (!config.TryGetSkillLevelTable(skill.LevelTableId, out var table) || table?.Levels == null) continue;

                for (var levelIndex = 0; levelIndex < table.Levels.Count; levelIndex++)
                {
                    if (table.Levels[levelIndex]?.Cost > 0) return true;
                }
            }

            return false;
        }

        private static void ValidateCharacters(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var character in All<CharacterMO>(config))
            {
                if (character == null) continue;
                var path = $"character.{character.Id}";

                OptionalRef(Ref<ModelMO>(config.TryGetModel), character.ModelId, report, path + ".modelId", "model", character.Id);
                RequiredRef(Ref<BattleAttributeTemplateMO>(config.TryGetAttributeTemplate), character.AttributeTemplateId, report, path + ".attributeTemplateId", "attribute template", character.Id);
                ValidateRefs(Ref<SkillMO>(config.TryGetSkill), character.SkillIds, report, path + ".skillIds", "skill", character.Id);
                ValidateRefs(Ref<PassiveSkillMO>(config.TryGetPassiveSkill), character.PassiveSkillIds, report, path + ".passiveSkillIds", "passive skill", character.Id);
            }
        }

        private static void ValidateSkills(
            MobaConfigDatabase config,
            TriggerPlanJsonDatabase triggers,
            MobaEventSubscriptionRegistry eventRegistry,
            MobaRuntimeValidationReport report)
        {
            TryGetRef<SkillButtonTemplateMO> findButton = config.TryGetSkillButtonTemplate;
            TryGetRef<SkillLevelTableMO> findLevels = config.TryGetSkillLevelTable;
            TryGetRef<SkillFlowMO> findFlow = config.TryGetSkillFlow;
            foreach (var skill in All<SkillMO>(config))
            {
                if (skill == null) continue;
                var path = $"skill.{skill.Id}";

                OptionalRef(findButton, skill.SkillButtonTemplateId, report, path + ".skillButtonTemplateId", "skill button template", skill.Id);
                OptionalRef(findLevels, skill.LevelTableId, report, path + ".levelTableId", "skill level table", skill.Id);
                OptionalRef(findFlow, skill.PreCastFlowId, report, path + ".preCastFlowId", "pre-cast skill flow", skill.Id);
                RequiredRef(findFlow, skill.CastFlowId, report, path + ".castFlowId", "cast skill flow", skill.Id);

                if (skill.CastConflictGroup < 0 || skill.InterruptPriority < 0 ||
                    skill.TargetLostPolicy < (int)SkillTargetLostPolicy.Legacy ||
                    skill.TargetLostPolicy > (int)SkillTargetLostPolicy.Reacquire ||
                    (skill.TargetLostPolicy == (int)SkillTargetLostPolicy.Reacquire &&
                     skill.RequiredTargetQueryId <= 0 && skill.Range <= 0))
                {
                    report.Error(Source, path + ".castPolicy", "Invalid skill conflict, interrupt or target-loss policy.",
                        skill.Id.ToString(), code: "moba.skill.contract.invalid_cast_policy",
                        category: MobaRuntimeValidationCategory.Config, businessNumericId: skill.Id);
                }

                if (skill.CooldownMs < 0)
                {
                    report.Error(
                        Source,
                        path + ".cooldownMs",
                        "skill cooldown is negative.",
                        skill.Id.ToString(),
                        code: "moba.skill.configuration.negative_cooldown",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: skill.Id);
                }

                var hasPositiveCost = ValidateSkillLevelConfiguration(config, skill, report, path);
                ValidateSkillResourceContract(config, skill, hasPositiveCost, report, path);

                if (skill.Range < 0)
                {
                    report.Warning(Source, path + ".range", "skill range is negative.", skill.Id.ToString());
                }

                if (skill.CastFlowId > 0 && config.TryGetSkillFlow(skill.CastFlowId, out var castFlow))
                {
                    var castPath = $"{path}.castFlow.{skill.CastFlowId}";
                    ValidateSkillFlow(config, triggers, report, castFlow, castPath, skill.Id, eventRegistry);
                    ValidateExplicitCommitFlow(castFlow, report, castPath, skill.Id);
                }

                if (skill.PreCastFlowId > 0 && config.TryGetSkillFlow(skill.PreCastFlowId, out var preCastFlow))
                {
                    ValidateSkillFlow(config, triggers, report, preCastFlow, $"skill.{skill.Id}.preCastFlow.{skill.PreCastFlowId}", skill.Id, eventRegistry);
                }
            }

            ValidateDerivedSkillGraph(config, report);
        }

        private static bool ValidateSkillLevelConfiguration(
            MobaConfigDatabase config,
            SkillMO skill,
            MobaRuntimeValidationReport report,
            string path)
        {
            if (skill.LevelTableId <= 0) return false;
            if (!config.TryGetSkillLevelTable(skill.LevelTableId, out var table) || table == null) return false;

            var levels = table.Levels;
            if (levels == null || levels.Count == 0)
            {
                report.Error(
                    Source,
                    path + ".levelTable.levels",
                    "skill level table has no levels.",
                    skill.Id.ToString(),
                    code: "moba.skill.configuration.empty_level_table",
                    category: MobaRuntimeValidationCategory.Config,
                    businessNumericId: skill.Id);
                return false;
            }

            var hasPositiveCost = false;
            for (var i = 0; i < levels.Count; i++)
            {
                var level = levels[i];
                var levelPath = $"{path}.levelTable.levels[{i}]";
                if (level == null)
                {
                    report.Error(
                        Source,
                        levelPath,
                        "skill level entry is null.",
                        skill.Id.ToString(),
                        code: "moba.skill.configuration.null_level",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: skill.Id);
                    continue;
                }

                if (!table.TryCreateParameterSnapshot(i + 1, skill.Id, out _, out var parameterError))
                {
                    report.Error(
                        Source,
                        levelPath + ".params",
                        parameterError,
                        skill.Id.ToString(),
                        code: "moba.skill.configuration.invalid_level_parameters",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: skill.Id);
                }

                if (level.Cost < 0)
                {
                    report.Error(
                        Source,
                        levelPath + ".cost",
                        "skill level cost is negative.",
                        skill.Id.ToString(),
                        code: "moba.skill.configuration.negative_cost",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: skill.Id);
                }
                else if (level.Cost > 0)
                {
                    hasPositiveCost = true;
                }

                if (level.CooldownMs < 0)
                {
                    report.Error(
                        Source,
                        levelPath + ".cooldownMs",
                        "skill level cooldown is negative.",
                        skill.Id.ToString(),
                        code: "moba.skill.configuration.negative_level_cooldown",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: skill.Id);
                }
            }

            return hasPositiveCost;
        }

        private static void ValidateExplicitCommitFlow(SkillFlowMO flow, MobaRuntimeValidationReport report, string path, int skillId)
        {
            if (flow?.Phases == null) return;
            var reservationCount = 0;
            var requiredCommitCount = 0;
            var invalid = !CheckExplicitCommitSequence(flow.Phases, ref reservationCount, ref requiredCommitCount);
            if (reservationCount == 0 && requiredCommitCount == 0) return;
            if (!invalid && reservationCount == 1 && requiredCommitCount == 1) return;
            report.Error(Source, path + ".phases",
                "Explicit economy reservation requires exactly one later, required CommitPoint on the sequential cast path.",
                skillId.ToString(), code: "moba.skill.contract.explicit_commit_order",
                category: MobaRuntimeValidationCategory.Config, businessNumericId: skillId);
        }

        private static bool CheckExplicitCommitSequence(IReadOnlyList<SkillPhaseDTO> phases,
            ref int reservationCount, ref int requiredCommitCount)
        {
            if (phases == null) return true;
            var valid = true;
            for (var i = 0; i < phases.Count; i++)
            {
                var phase = phases[i];
                if (phase == null) continue;
                var type = (SkillPhaseType)phase.Type;
                if (type == SkillPhaseType.Sequence)
                {
                    valid &= CheckExplicitCommitSequence(phase.Children, ref reservationCount, ref requiredCommitCount);
                    continue;
                }
                if (type == SkillPhaseType.Economy &&
                    (SkillEconomyOperation)(phase.Economy?.Operation ?? -1) == SkillEconomyOperation.ReserveCast &&
                    phase.Economy.RequireExplicitCommit)
                    reservationCount++;
                if (type == SkillPhaseType.CommitPoint &&
                    phase.CommitPoint?.RequireEconomyReservation == true)
                {
                    if (reservationCount != 1) valid = false;
                    requiredCommitCount++;
                }
                if (type == SkillPhaseType.Parallel || type == SkillPhaseType.Race || type == SkillPhaseType.Repeat)
                {
                    var nestedReservations = 0;
                    var nestedCommits = 0;
                    CheckExplicitCommitSequence(phase.Children, ref nestedReservations, ref nestedCommits);
                    if (phase.Repeat?.Phase != null)
                        CheckExplicitCommitSequence(new[] { phase.Repeat.Phase }, ref nestedReservations, ref nestedCommits);
                    if (nestedReservations > 0 || nestedCommits > 0) valid = false;
                    reservationCount += nestedReservations;
                    requiredCommitCount += nestedCommits;
                }
            }
            return valid;
        }

        private static void ValidateSkillResourceContract(
            MobaConfigDatabase config,
            SkillMO skill,
            bool hasPositiveCost,
            MobaRuntimeValidationReport report,
            string path)
        {
            if (!hasPositiveCost) return;

            if (skill.SkillType == SkillType.NormalAttack)
            {
                report.Error(
                    Source,
                    path + ".levelTable.levels",
                    "normal attack skill must have zero resource cost.",
                    skill.Id.ToString(),
                    code: "moba.skill.contract.normal_attack_has_cost",
                    category: MobaRuntimeValidationCategory.Config,
                    businessNumericId: skill.Id);
                return;
            }

            if (skill.CastFlowId <= 0 ||
                !config.TryGetSkillFlow(skill.CastFlowId, out var flow) ||
                flow == null)
            {
                return;
            }

            var hasRelease = ContainsSkillRulePlanTrigger(flow.Phases, DefaultSkillReleaseTriggerId);
            var hasCommit = ContainsSkillRulePlanTrigger(flow.Phases, DefaultSkillCommitTriggerId);
            // Explicit reservations use the required CommitPoint contract instead
            // of the legacy default commit RulePlan. Require the same validated
            // sequential pairing used by ValidateExplicitCommitFlow.
            var reservationCount = 0;
            var requiredCommitCount = 0;
            var explicitSequenceValid = CheckExplicitCommitSequence(flow.Phases, ref reservationCount, ref requiredCommitCount);
            hasCommit |= explicitSequenceValid && reservationCount == 1 && requiredCommitCount == 1;
            if (hasRelease && hasCommit) return;

            report.Error(
                Source,
                path + $".castFlow.{skill.CastFlowId}.phases",
                $"nonzero-cost active skill requires paired default release and commit RulePlan phases. release={hasRelease}, commit={hasCommit}.",
                skill.Id.ToString(),
                code: "moba.skill.contract.release_commit_required",
                category: MobaRuntimeValidationCategory.Config,
                businessNumericId: skill.Id);
        }

        private static bool ContainsSkillRulePlanTrigger(IReadOnlyList<SkillPhaseDTO> phases, int triggerId)
        {
            if (phases == null || phases.Count == 0) return false;
            for (var i = 0; i < phases.Count; i++)
            {
                if (ContainsSkillRulePlanTrigger(phases[i], triggerId)) return true;
            }

            return false;
        }

        private static bool ContainsSkillRulePlanTrigger(SkillPhaseDTO phase, int triggerId)
        {
            if (phase == null) return false;
            if ((SkillPhaseType)phase.Type == SkillPhaseType.RulePlan &&
                phase.RulePlan?.TriggerIds != null)
            {
                for (var i = 0; i < phase.RulePlan.TriggerIds.Length; i++)
                {
                    if (phase.RulePlan.TriggerIds[i] == triggerId) return true;
                }
            }

            if (ContainsSkillRulePlanTrigger(phase.Children, triggerId)) return true;
            return phase.Repeat?.Phase != null &&
                   ContainsSkillRulePlanTrigger(phase.Repeat.Phase, triggerId);
        }

        private static void ValidateSkillButtonTemplates(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var template in All<SkillButtonTemplateMO>(config))
            {
                if (template == null) continue;
                var path = $"skillButtonTemplate.{template.Id}";

                WarnIfOutsideRange(report, path, ".aimMode", template.AimMode, 0, 1, "skill aim mode", template.Id);
                WarnIfOutsideRange(report, path, ".indicatorShape", template.IndicatorShape, 0, 8, "skill aim indicator shape", template.Id);
                WarnIfOutsideRange(report, path, ".usePointMode", template.UsePointMode, 0, 2, "skill use point mode", template.Id);

                WarnIfNegative(report, path, ".longPressSeconds", template.LongPressSeconds, "skill button long press duration", template.Id);
                WarnIfNegative(report, path, ".dragThreshold", template.DragThreshold, "skill button drag threshold", template.Id);
                WarnIfNegative(report, path, ".aimMaxRadius", template.AimMaxRadius, "skill aim max radius", template.Id);
                WarnIfNegative(report, path, ".indicatorWorldWidth", template.IndicatorWorldWidth, "skill aim indicator world width", template.Id);
                WarnIfNegative(report, path, ".selectRange", template.SelectRange, "skill target select range", template.Id);
                WarnIfNegative(report, path, ".sectorAngleDegrees", template.SectorAngleDegrees, "skill sector angle", template.Id);
                WarnIfNegative(report, path, ".dashDistance", template.DashDistance, "skill dash distance", template.Id);
                WarnIfNegative(report, path, ".lockOnDurationMs", template.LockOnDurationMs, "skill lock-on duration", template.Id);
                WarnIfNegative(report, path, ".fanRadius", template.FanRadius, "skill fan radius", template.Id);
                WarnIfNegative(report, path, ".fanAngleDegrees", template.FanAngleDegrees, "skill fan angle", template.Id);
                WarnIfNegative(report, path, ".selfRadius", template.SelfRadius, "skill self radius", template.Id);
                WarnIfNegative(report, path, ".lockProjectileRadius", template.LockProjectileRadius, "skill lock projectile radius", template.Id);
            }
        }

        private static void WarnIfNegative(MobaRuntimeValidationReport report, string path, string field, float value, string label, int businessId)
        {
            if (value < 0f)
            {
                report.Warning(Source, path + field, label + " is negative.", businessId.ToString());
            }
        }

        private static void WarnIfNegative(MobaRuntimeValidationReport report, string path, string field, int value, string label, int businessId)
        {
            if (value < 0)
            {
                report.Warning(Source, path + field, label + " is negative.", businessId.ToString());
            }
        }

        private static void WarnIfOutsideRange(MobaRuntimeValidationReport report, string path, string field, int value, int minimum, int maximum, string label, int businessId)
        {
            if (value < minimum || value > maximum)
            {
                report.Warning(Source, path + field, label + $" value {value} is outside supported range [{minimum}, {maximum}].", businessId.ToString());
            }
        }

        private static void ValidatePassiveSkills(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report)
        {
            foreach (var passive in All<PassiveSkillMO>(config))
            {
                if (passive == null) continue;
                ValidateTableTriggerRefs(MobaTableTriggerReferenceCatalog.PassiveSkills, passive, triggers, report, $"passiveSkill.{passive.Id}", passive.Id);
                ValidateRefs(Ref<ContinuousProcessMO>(config.TryGetContinuousProcess), passive.ContinuousProcessIds, report, $"passiveSkill.{passive.Id}.continuousProcessIds", "continuous process", passive.Id);
            }
        }

        private static void ValidateBuffs(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report)
        {
            foreach (var buff in All<BuffMO>(config))
            {
                if (buff == null) continue;
                var path = $"buff.{buff.Id}";

                if (buff.DurationMs < 0)
                {
                    report.Warning(Source, path + ".durationMs", "buff duration is negative; use zero only for explicit instant/permanent semantics.", buff.Id.ToString());
                }

                if (buff.MaxStacks < 0)
                {
                    report.Warning(Source, path + ".maxStacks", "buff max stacks is negative.", buff.Id.ToString());
                }

                if (buff.IntervalMs < 0)
                {
                    report.Warning(Source, path + ".intervalMs", "buff interval is negative.", buff.Id.ToString());
                }

                if (buff.IntervalMs <= 0 && buff.OnIntervalEffects != null && buff.OnIntervalEffects.Count > 0)
                {
                    report.Warning(Source, path + ".intervalMs", "buff has interval effects but no positive interval configured.", buff.Id.ToString());
                }

                if (buff.IntervalMs > 0 && (buff.OnIntervalEffects == null || buff.OnIntervalEffects.Count == 0))
                {
                    report.Warning(Source, path + ".onIntervalEffects", "buff interval is configured but no interval effects are defined.", buff.Id.ToString());
                }

                if (buff.StackingPolicy == BuffStackingPolicy.IgnoreIfExists && buff.MaxStacks > 1)
                {
                    report.Warning(Source, path + ".stackingPolicy", "ignore-if-exists buff should not rely on multi-stack semantics.", buff.Id.ToString());
                }

                if (!Enum.IsDefined(typeof(BuffDispelPolicy), buff.DispelPolicy))
                {
                    report.Error(
                        Source,
                        path + ".dispelPolicy",
                        $"buff dispel policy value {(int)buff.DispelPolicy} is not supported.",
                        buff.Id.ToString(),
                        code: "moba.buff.dispel.invalid_policy",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: buff.Id);
                }

                if (buff.DispelCategory < 0)
                {
                    report.Error(
                        Source,
                        path + ".dispelCategory",
                        "buff dispel category cannot be negative.",
                        buff.Id.ToString(),
                        code: "moba.buff.dispel.negative_category",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: buff.Id);
                }

                if (buff.DispelPolicy == BuffDispelPolicy.Undispellable && buff.DispelCategory > 0)
                {
                    report.Warning(
                        Source,
                        path + ".dispelCategory",
                        "undispellable buff ignores its configured dispel category.",
                        buff.Id.ToString(),
                        code: "moba.buff.dispel.redundant_category",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: buff.Id);
                }

                if (buff.DispelPolicy == BuffDispelPolicy.Undispellable &&
                    buff.DispelBlockedByTags != null &&
                    buff.DispelBlockedByTags.Count > 0)
                {
                    report.Warning(
                        Source,
                        path + ".dispelBlockedByTags",
                        "undispellable buff ignores its configured dispel-blocking tags.",
                        buff.Id.ToString(),
                        code: "moba.buff.dispel.redundant_blocked_tags",
                        category: MobaRuntimeValidationCategory.Config,
                        businessNumericId: buff.Id);
                }

                ValidateTableTriggerRefs(MobaTableTriggerReferenceCatalog.Buffs, buff, triggers, report, path, buff.Id);
                OptionalRef(Ref<ContinuousTagTemplateMO>(config.TryGetContinuousTagTemplate), buff.ContinuousTagTemplateId, report, path + ".continuousTagTemplateId", "continuous tag template", buff.Id);
                OptionalRef((int id, out PresentationTemplateMO value) => TryGetTableRef(config, id, out value), buff.PresentationTemplateId, report, path + ".presentationTemplateId", "presentation template", buff.Id);

                ValidateBuffModifiers(config, buff, report);
            }
        }

        private static void ValidateContinuousProcesses(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report)
        {
            foreach (var process in All<ContinuousProcessMO>(config))
            {
                if (process == null) continue;
                var path = $"continuousProcess.{process.Id}";

                if (process.DurationMs < 0)
                {
                    report.Warning(Source, path + ".durationMs", "continuous process duration is negative; use zero only for explicit indefinite semantics.", process.Id.ToString());
                }

                if (process.IntervalMs < 0)
                {
                    report.Warning(Source, path + ".intervalMs", "continuous process interval is negative.", process.Id.ToString());
                }

                if (process.IntervalMs <= 0 && process.IntervalTriggerIds != null && process.IntervalTriggerIds.Count > 0)
                {
                    report.Warning(Source, path + ".intervalMs", "continuous process has interval triggers but no positive interval configured.", process.Id.ToString());
                }

                if (process.IntervalMs > 0 && (process.IntervalTriggerIds == null || process.IntervalTriggerIds.Count == 0))
                {
                    report.Warning(Source, path + ".intervalTriggerIds", "continuous process interval is configured but no interval triggers are defined.", process.Id.ToString());
                }

                if (process.OutOfCombatSeconds < 0)
                {
                    report.Warning(Source, path + ".outOfCombatSeconds", "continuous process out-of-combat threshold is negative.", process.Id.ToString());
                }

                ValidateTableTriggerRefs(MobaTableTriggerReferenceCatalog.ContinuousProcesses, process, triggers, report, path, process.Id);
                OptionalRef(Ref<ContinuousTagTemplateMO>(config.TryGetContinuousTagTemplate), process.ContinuousTagTemplateId, report, path + ".continuousTagTemplateId", "continuous tag template", process.Id);
                ValidateContinuousModifiers(config, process.Modifiers, report, path + ".modifiers", process.Id);
            }
        }

        private static void ValidateBuffModifiers(MobaConfigDatabase config, BuffMO buff, MobaRuntimeValidationReport report)
        {
            ValidateContinuousModifiers(config, buff.Modifiers, report, $"buff.{buff.Id}.modifiers", buff.Id);
        }

        private static void ValidateContinuousModifiers(MobaConfigDatabase config, IReadOnlyList<ContinuousModifierMO> modifiers, MobaRuntimeValidationReport report, string path, int businessId)
        {
            if (modifiers == null || modifiers.Count == 0) return;

            for (int i = 0; i < modifiers.Count; i++)
            {
                var modifier = modifiers[i];
                if (modifier == null) continue;

                var itemPath = $"{path}[{i}]";
                if (modifier.TargetKind <= 0)
                {
                    report.Error(Source, itemPath + ".targetKind", "modifier target kind is empty.", businessId.ToString());
                }

                if (modifier.TargetId <= 0)
                {
                    report.Error(Source, itemPath + ".targetId", "modifier target id is empty.", businessId.ToString());
                }

                if (modifier.TargetKind == MobaContinuousModifierTargetKind.Attribute)
                {
                    if (!Enum.IsDefined(typeof(BattleAttributeType), modifier.TargetId) ||
                        modifier.TargetId == (int)BattleAttributeType.None)
                    {
                        report.Error(Source, itemPath + ".targetId", "battle attribute type id is invalid.", businessId.ToString());
                    }
                }
                else if (modifier.TargetKind == MobaContinuousModifierTargetKind.SkillParameter)
                {
                    ValidateSkillParameterModifierTarget(modifier.TargetId, modifier.Op, report, itemPath + ".targetId", businessId);
                }
                else if (modifier.TargetKind == MobaContinuousModifierTargetKind.StateMachineParameter &&
                         !MobaCharacterHfsmParameterService.IsValidOperation(modifier.TargetId, modifier.Op))
                {
                    report.Error(Source, itemPath + ".targetId",
                        "state machine parameter target id or modifier operation is invalid.", businessId.ToString());
                }
                else if (modifier.TargetKind == MobaContinuousModifierTargetKind.SkillSlotCandidate &&
                         (!config.TryGetSkill(modifier.CandidateSkillId, out var candidateSkill) ||
                          candidateSkill == null))
                {
                    report.Error(Source, itemPath + ".candidateSkillId",
                        "skill slot candidate is invalid.", businessId.ToString());
                }
            }
        }

        private static void ValidateSkillParameterModifierTarget(int targetId, int op, MobaRuntimeValidationReport report, string path, int businessId)
        {
            if (!MobaSkillParamModifierKeys.TryResolve(targetId, out _))
                report.Error(Source, path, "modifier parameter id is not registered.", businessId.ToString());
            else if (!MobaSkillParamModifierKeys.SupportsOperation(targetId, op))
                report.Error(Source, path, "modifier operation is not allowed for this parameter.", businessId.ToString());
        }

        private static void ValidateProjectiles(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report)
        {
            foreach (var projectile in All<ProjectileMO>(config))
            {
                if (projectile == null) continue;
                var path = $"projectile.{projectile.Id}";

                ValidateTableTriggerRefs(MobaTableTriggerReferenceCatalog.Projectiles, projectile, triggers, report, path, projectile.Id);

                if (projectile.Speed < 0f)
                {
                    report.Warning(Source, path + ".speed", "projectile speed is negative.", projectile.Id.ToString());
                }

                if (projectile.LifetimeMs < 0)
                {
                    report.Warning(Source, path + ".lifetimeMs", "projectile lifetime is negative.", projectile.Id.ToString());
                }

                if (projectile.MaxDistance < 0f)
                {
                    report.Warning(Source, path + ".maxDistance", "projectile max distance is negative.", projectile.Id.ToString());
                }

                if (!projectile.TryResolveRuntimeSettings(out _, out _, out _, out var hitPolicyError))
                {
                    report.Error(Source, path + ".hitPolicy", hitPolicyError, projectile.Id.ToString());
                }
            }
        }

        private static void ValidateProjectileLaunchers(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var launcher in All<ProjectileLauncherMO>(config))
            {
                if (launcher == null) continue;
                var path = $"projectileLauncher.{launcher.Id}";

                if (launcher.EmitterType == ProjectileEmitterType.None)
                {
                    report.Error(Source, path + ".emitterType", "projectile launcher emitter type is None.", launcher.Id.ToString());
                }

                if (launcher.DurationMs < 0)
                {
                    report.Warning(Source, path + ".durationMs", "projectile launcher duration is negative.", launcher.Id.ToString());
                }

                if (launcher.IntervalMs < 0)
                {
                    report.Warning(Source, path + ".intervalMs", "projectile launcher interval is negative.", launcher.Id.ToString());
                }

                if (launcher.DurationMs > 0 && launcher.IntervalMs <= 0)
                {
                    report.Error(Source, path + ".intervalMs", "projectile launcher duration requires a positive interval.", launcher.Id.ToString());
                }

                if (launcher.CountPerShot <= 0)
                {
                    report.Error(Source, path + ".countPerShot", "projectile launcher count per shot must be greater than zero.", launcher.Id.ToString());
                }
            }
        }

        private static void ValidateSummons(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var summon in All<SummonMO>(config))
            {
                if (summon == null) continue;
                var path = $"summon.{summon.Id}";

                OptionalRef(Ref<ModelMO>(config.TryGetModel), summon.ModelId, report, path + ".modelId", "model", summon.Id);
                RequiredRef(Ref<BattleAttributeTemplateMO>(config.TryGetAttributeTemplate), summon.AttributeTemplateId, report, path + ".attributeTemplateId", "attribute template", summon.Id);
                if (summon.InheritAttributeConfigId > 0)
                {
                    RequiredRef(Ref<SummonAttrInheritMO>(config.TryGetSummonAttrInherit),
                        summon.InheritAttributeConfigId, report, path + ".inheritAttributeConfigId",
                        "summon attribute inheritance", summon.Id);
                }
                ValidateRefs(Ref<SkillMO>(config.TryGetSkill), summon.SkillIds, report, path + ".skillIds", "skill", summon.Id);
                ValidateRefs(Ref<PassiveSkillMO>(config.TryGetPassiveSkill), summon.PassiveSkillIds, report, path + ".passiveSkillIds", "passive skill", summon.Id);
                ValidateRefs(Ref<ComponentTemplateMO>(config.TryGetComponentTemplate), summon.DefaultComponentTemplateIds, report, path + ".defaultComponentTemplateIds", "component template", summon.Id);

                if (summon.LifetimeMs < 0)
                {
                    report.Warning(Source, path + ".lifetimeMs", "summon lifetime is negative.", summon.Id.ToString());
                }

                if (summon.MaxAlivePerOwner < 0)
                {
                    report.Warning(Source, path + ".maxAlivePerOwner", "summon max alive per owner is negative.", summon.Id.ToString());
                }

                var scales = summon.AttrScales;
                if (scales == null) continue;
                for (int i = 0; i < scales.Count; i++)
                {
                    var scale = scales[i];
                    if (scale == null) continue;
                    RequiredRef(Ref<AttrTypeMO>(config.TryGetAttrType), scale.AttrId, report, $"{path}.attrScales[{i}].attrId", "attribute type", summon.Id);
                }
            }
        }

        private static void ValidateAreas(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report)
        {
            foreach (var area in All<AoeMO>(config))
            {
                if (area == null) continue;
                var path = $"aoe.{area.Id}";

                OptionalRef(Ref<ModelMO>(config.TryGetModel), area.ModelId, report, path + ".modelId", "model", area.Id);
                if (area.VfxId < 0)
                {
                    report.Warning(Source, path + ".vfxId", "area vfx id is negative.", area.Id.ToString());
                }

                if (area.AttachMode < 0)
                {
                    report.Warning(Source, path + ".attachMode", "area attach mode is negative.", area.Id.ToString());
                }

                ValidateTableTriggerRefs(MobaTableTriggerReferenceCatalog.Areas, area, triggers, report, path, area.Id);

                if (area.Radius < 0f)
                {
                    report.Warning(Source, path + ".radius", "area radius is negative.", area.Id.ToString());
                }

                if (area.DelayMs < 0)
                {
                    report.Warning(Source, path + ".delayMs", "area delay is negative.", area.Id.ToString());
                }

                if (area.DurationMs <= 0)
                {
                    report.Error(Source, path + ".durationMs", "area duration must be positive.", area.Id.ToString());
                }

                if (area.MaxTargets < 0)
                {
                    report.Warning(Source, path + ".maxTargets", "area max targets is negative.", area.Id.ToString());
                }

                if (area.IntervalMs < 0)
                {
                    report.Warning(Source, path + ".intervalMs", "area interval is negative.", area.Id.ToString());
                }
            }
        }

        public static void ValidateSpawnAreaEffectiveTimings(
            TriggerPlanJsonDatabase triggers,
            Func<int, AoeMO> resolveArea,
            MobaRuntimeValidationReport report)
        {
            if (triggers == null || resolveArea == null || report == null) return;

            var records = triggers.Records;
            if (records == null) return;

            var spawnAreaId = TriggeringConstants.SpawnAreaId;
            for (var recordIndex = 0; recordIndex < records.Count; recordIndex++)
            {
                var record = records[recordIndex];
                if (record.ExecutionRoot == null)
                {
                    var actions = record.Plan.Actions;
                    if (actions == null) continue;
                    for (var index = 0; index < actions.Length; index++)
                    {
                        if (!actions[index].Id.Equals(spawnAreaId)) continue;
                        ValidateSpawnAreaEffectiveTiming(in actions[index], record.TriggerId,
                            $"trigger.{record.TriggerId}.plan.actions[{index}]", resolveArea, report);
                    }
                    continue;
                }
                foreach (var (action, actionPath) in MobaEffectiveTriggerActions.Enumerate(record, $"trigger.{record.TriggerId}.plan"))
                {
                    if (!action.Id.Equals(spawnAreaId)) continue;

                    ValidateSpawnAreaEffectiveTiming(
                        in action,
                        record.TriggerId,
                        actionPath,
                        resolveArea,
                        report);
                }
            }
        }

        private static void ValidateSpawnAreaEffectiveTiming(
            in ActionCallPlan action,
            int triggerId,
            string actionPath,
            Func<int, AoeMO> resolveArea,
            MobaRuntimeValidationReport report)
        {
            if (!TryFindActionArg(
                    in action,
                    out var areaIdArg,
                    "area_id", "areaid", "aoe_id", "aoeid", "id")
                || !TryReadConstantInt(in areaIdArg, out var areaId)
                || areaId <= 0)
            {
                return;
            }

            var area = resolveArea(areaId);
            if (area == null
                || area.DelayMs <= 0
                || area.OnDelayTriggerIds == null
                || area.OnDelayTriggerIds.Length == 0)
            {
                return;
            }

            if (TryFindActionArg(
                    in action,
                    out var durationFramesArg,
                    "duration_frames", "durationframes", "lifetime_frames", "lifetimeframes"))
            {
                if (!TryReadConstantInt(in durationFramesArg, out var durationFrames)
                    || durationFrames > 0)
                {
                    return;
                }
            }

            var hasDurationOverride = TryFindActionArg(
                in action,
                out var durationMsArg,
                "duration_ms", "durationms", "lifetime_ms", "lifetimems");
            var durationOverrideMs = 0;
            if (hasDurationOverride
                && !TryReadConstantInt(in durationMsArg, out durationOverrideMs))
            {
                return;
            }

            var effectiveDurationMs = hasDurationOverride && durationOverrideMs > 0
                ? durationOverrideMs
                : area.DurationMs;
            if (effectiveDurationMs >= area.DelayMs) return;

            var path = actionPath + ".args.duration_ms";
            report.Error(
                Source,
                path,
                "spawn_area effective duration expires before its delayed trigger can execute. "
                + $"triggerId={triggerId}, areaId={areaId}, "
                + $"configDurationMs={area.DurationMs}, "
                + $"overrideDurationMs={(hasDurationOverride ? durationOverrideMs : 0)}, "
                + $"effectiveDurationMs={effectiveDurationMs}, delayMs={area.DelayMs}",
                triggerId.ToString(),
                code: "moba.trigger.plan.spawn_area_effective_duration_before_delay",
                category: MobaRuntimeValidationCategory.Config,
                businessNumericId: triggerId);
        }

        private static bool TryFindActionArg(
            in ActionCallPlan action,
            out ActionArgValue value,
            params string[] aliases)
        {
            value = default;
            if (action.Args == null || action.Args.Count == 0) return false;

            foreach (var pair in action.Args)
            {
                for (var aliasIndex = 0; aliasIndex < aliases.Length; aliasIndex++)
                {
                    if (!string.Equals(
                            pair.Key,
                            aliases[aliasIndex],
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    value = pair.Value;
                    return true;
                }
            }

            return false;
        }

        private static bool TryReadConstantInt(
            in ActionArgValue value,
            out int result)
        {
            result = 0;
            if (value.Ref.Kind != ENumericValueRefKind.Const
                || double.IsNaN(value.Ref.ConstValue)
                || double.IsInfinity(value.Ref.ConstValue))
            {
                return false;
            }

            var rounded = Math.Round(value.Ref.ConstValue);
            if (rounded < int.MinValue || rounded > int.MaxValue) return false;

            result = (int)rounded;
            return true;
        }

        private static void ValidateGameplay(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report)
        {
            foreach (var gameplay in All<GameplayMO>(config))
            {
                if (gameplay == null) continue;
                ValidateTableTriggerRefs(MobaTableTriggerReferenceCatalog.Gameplays, gameplay, triggers, report, $"gameplay.{gameplay.Id}", gameplay.Id);

                if (gameplay.DefaultDurationMs < 0)
                {
                    report.Warning(Source, $"gameplay.{gameplay.Id}.defaultDurationMs", "gameplay default duration is negative.", gameplay.Id.ToString());
                }
            }
        }

        private static void ValidateContinuousTagTemplates(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var template in All<ContinuousTagTemplateMO>(config))
            {
                if (template == null) continue;
                var path = $"continuousTagTemplate.{template.Id}";
                WarnEmptyName(template.Name, report, path + ".name", template.Id);
            }
        }

        /// <summary>
        /// 检查单条流程及其阶段引用，不替换配置库中的流程，也不执行技能装配级校验。
        /// </summary>
        public static void ValidateSkillFlow(
            MobaConfigDatabase config,
            TriggerPlanJsonDatabase triggers,
            MobaRuntimeValidationReport report,
            SkillFlowMO flow,
            string path,
            int businessId,
            MobaEventSubscriptionRegistry eventRegistry = null)
        {
            if (flow == null) return;
            OptionalRef(Ref<ContinuousTagTemplateMO>(config.TryGetContinuousTagTemplate), flow.PipelineContinuousTagTemplateId, report, path + ".pipelineContinuousTagTemplateId", "continuous tag template", businessId);

            if (flow.Phases == null || flow.Phases.Count == 0)
            {
                report.Error(
                    Source,
                    path + ".phases",
                    "skill flow must contain at least one phase; runtime pipeline construction cannot proceed.",
                    businessId.ToString(),
                    code: "moba.skill.configuration.empty_flow",
                    category: MobaRuntimeValidationCategory.Skill,
                    businessNumericId: businessId);
                return;
            }

            for (int i = 0; i < flow.Phases.Count; i++)
            {
                ValidateSkillPhase(config, triggers, eventRegistry, report, flow.Phases[i], $"{path}.phases[{i}]", businessId);
            }

            var expandedCount = CountExpandedPhases(flow.Phases, MaxExpandedSkillFlowPhaseCount + 1L);
            if (expandedCount > MaxExpandedSkillFlowPhaseCount)
            {
                report.Error(
                    Source,
                    path + ".phases",
                    $"skill flow expands to more than {MaxExpandedSkillFlowPhaseCount} phases; split the flow or reduce repeat counts.",
                    businessId.ToString());
            }
        }

        private static void ValidateSummonAttributeInherits(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            foreach (var inherit in All<SummonAttrInheritMO>(config))
            {
                if (inherit == null) continue;
                var path = $"summonAttributeInherit.{inherit.Id}";
                var scales = inherit.Scales;
                if (scales == null || scales.Count == 0)
                {
                    report.Warning(Source, path + ".scales", "summon attribute inheritance profile has no scales.", inherit.Id.ToString());
                    continue;
                }

                for (int i = 0; i < scales.Count; i++)
                {
                    var scale = scales[i];
                    if (scale == null) continue;
                    RequiredRef(Ref<AttrTypeMO>(config.TryGetAttrType), scale.AttrId, report,
                        $"{path}.scales[{i}].attrId", "attribute type", inherit.Id);
                    if (float.IsNaN(scale.Ratio) || float.IsInfinity(scale.Ratio))
                    {
                        report.Error(Source, $"{path}.scales[{i}].ratio", "summon attribute inheritance ratio must be finite.", inherit.Id.ToString());
                    }
                    if (float.IsNaN(scale.Add) || float.IsInfinity(scale.Add))
                    {
                        report.Error(Source, $"{path}.scales[{i}].add", "summon attribute inheritance add value must be finite.", inherit.Id.ToString());
                    }
                }
            }
        }

        private static void ValidateSkillPhase(
            MobaConfigDatabase config,
            TriggerPlanJsonDatabase triggers,
            MobaEventSubscriptionRegistry eventRegistry,
            MobaRuntimeValidationReport report,
            SkillPhaseDTO phase,
            string path,
            int businessId)
        {
            if (phase == null)
            {
                report.Error(
                    Source,
                    path,
                    "skill phase is null; runtime pipeline construction cannot proceed.",
                    businessId.ToString(),
                    code: "moba.skill.configuration.null_phase",
                    category: MobaRuntimeValidationCategory.Skill,
                    businessNumericId: businessId);
                return;
            }

            switch ((SkillPhaseType)phase.Type)
            {
                case SkillPhaseType.Checks:
                    report.Error(Source, path + ".type", "checks skill phase is deprecated; use RulePlan trigger conditions instead.", businessId.ToString());
                    break;
                case SkillPhaseType.Timeline:
                    if (phase.Timeline != null && phase.Timeline.CastGateTagTemplateId > 0 &&
                        (!config.TryGetContinuousTagTemplate(phase.Timeline.CastGateTagTemplateId, out var castGate) ||
                         castGate == null || !SkillTimelinePhase.IsCastGateTemplate(MobaContinuousTagTemplateRegistry.CreateRequirements(castGate))))
                        report.Error(Source, path + ".timeline.castGateTagTemplateId", "Timeline cast gate requires a Move/Turn grant-only template.", businessId.ToString());
                    ValidateTimelinePhase(report, phase.Timeline, path + ".timeline", businessId);
                    ValidateSkillPhaseTriggerRefs(triggers, report, phase, path, businessId);
                    break;
                case SkillPhaseType.Handlers:
                    report.Error(Source, path + ".type", "handlers skill phase is deprecated; use RulePlan trigger actions instead.", businessId.ToString());
                    break;
                case SkillPhaseType.RulePlan:
                    ValidateSkillPhaseTriggerRefs(triggers, report, phase, path, businessId);
                    break;
                case var kind when MobaSkillFlowTriggerReferences.UsesChildList(kind):
                    ValidateChildPhases(config, triggers, eventRegistry, report, phase.Children, path + ".children", businessId);
                    break;
                case SkillPhaseType.Repeat:
                    if (phase.Repeat == null)
                    {
                        report.Error(Source, path + ".repeat", "repeat phase has no repeat config.", businessId.ToString());
                    }
                    else
                    {
                        if (phase.Repeat.RepeatCount <= 0) report.Error(Source, path + ".repeat.repeatCount", "repeat count must be greater than zero.", businessId.ToString());
                        if (phase.Repeat.IntervalMs < 0) report.Error(Source, path + ".repeat.intervalMs", "repeat interval is negative.", businessId.ToString());
                        if (phase.Repeat.Phase == null) report.Error(Source, path + ".repeat.phase", "repeat phase has no explicit child phase.", businessId.ToString());
                        else ValidateSkillPhase(config, triggers, eventRegistry, report, phase.Repeat.Phase, path + ".repeat.phase", businessId);
                    }
                    break;
                case SkillPhaseType.Delay:
                    if (phase.Delay == null) report.Error(Source, path + ".delay", "delay phase has no delay config.", businessId.ToString());
                    else if (phase.Delay.DelayMs < 0) report.Error(Source, path + ".delay.delayMs", "delay is negative.", businessId.ToString());
                    break;
                case SkillPhaseType.WaitUntil:
                    ValidateWaitUntilPhase(report, phase.WaitUntil, path + ".waitUntil", businessId);
                    break;
                case SkillPhaseType.AwaitEvent:
                    ValidateAwaitEventPhase(eventRegistry, report, phase.AwaitEvent, path + ".awaitEvent", businessId);
                    break;
                case SkillPhaseType.Window:
                    ValidateWindowPhase(report, phase.Window, path + ".window", businessId);
                    ValidateSkillPhaseTriggerRefs(triggers, report, phase, path, businessId);
                    break;
                case SkillPhaseType.CommitPoint:
                    if (phase.CommitPoint == null)
                        report.Error(Source, path + ".commitPoint", "commit point phase has no config.", businessId.ToString());
                    else if (string.IsNullOrWhiteSpace(phase.CommitPoint.CommitId))
                        report.Error(Source, path + ".commitPoint.commitId", "commit id is required.", businessId.ToString());
                    break;
                case SkillPhaseType.Economy:
                    ValidateEconomyPhase(report, phase.Economy, path + ".economy", businessId);
                    break;
                case SkillPhaseType.DerivedSkill:
                    ValidateDerivedSkillPhase(config, report, phase.DerivedSkill, path + ".derivedSkill", businessId);
                    break;
                default:
                    report.Error(
                        Source,
                        path + ".type",
                        $"skill phase type '{phase.Type}' is not supported by the runtime pipeline.",
                        businessId.ToString(),
                        code: "moba.skill.configuration.unsupported_phase",
                        category: MobaRuntimeValidationCategory.Skill,
                        businessNumericId: businessId);
                    break;
            }
        }

        private static void ValidateChildPhases(
            MobaConfigDatabase config,
            TriggerPlanJsonDatabase triggers,
            MobaEventSubscriptionRegistry eventRegistry,
            MobaRuntimeValidationReport report,
            IReadOnlyList<SkillPhaseDTO> phases,
            string path,
            int businessId)
        {
            if (phases == null || phases.Count == 0)
            {
                report.Error(
                    Source,
                    path,
                    "composite skill phase must contain at least one child; runtime pipeline construction cannot proceed.",
                    businessId.ToString(),
                    code: "moba.skill.configuration.empty_composite_phase",
                    category: MobaRuntimeValidationCategory.Skill,
                    businessNumericId: businessId);
                return;
            }

            for (int i = 0; i < phases.Count; i++)
            {
                ValidateSkillPhase(config, triggers, eventRegistry, report, phases[i], $"{path}[{i}]", businessId);
            }
        }

        private static void ValidateWaitUntilPhase(MobaRuntimeValidationReport report, SkillWaitUntilPhaseDTO wait, string path, int businessId)
        {
            if (wait == null)
            {
                report.Error(Source, path, "waitUntil phase has no wait config.", businessId.ToString());
                return;
            }

            if (wait.TimeoutMs < 0) report.Error(Source, path + ".timeoutMs", "waitUntil timeout is negative.", businessId.ToString());
            else if (wait.TimeoutMs == 0) report.Warning(Source, path + ".timeoutMs", "waitUntil has no timeout and can keep the skill runtime alive indefinitely.", businessId.ToString());
            if (!SkillWaitConditionCatalog.TryValidate(wait, out var error))
            {
                report.Error(Source, path + ".condition", error, businessId.ToString());
            }
        }

        private static void ValidateEconomyPhase(MobaRuntimeValidationReport report, SkillEconomyPhaseDTO economy, string path, int businessId)
        {
            if (economy == null)
            {
                report.Error(Source, path, "economy phase has no config.", businessId.ToString());
                return;
            }

            if (!Enum.IsDefined(typeof(SkillEconomyOperation), economy.Operation))
                report.Error(Source, path + ".operation", "economy operation is not recognized.", businessId.ToString());
            if (economy.ResourceType < 0 || economy.ResourceType > (int)AbilityKit.Demo.Moba.Components.ResourceType.ComboPoint)
                report.Error(Source, path + ".resourceType", "resource type is not recognized.", businessId.ToString());
            if (float.IsNaN(economy.ResourceAmount) || float.IsInfinity(economy.ResourceAmount) || economy.ResourceAmount < 0f)
                report.Error(Source, path + ".resourceAmount", "resource amount must be finite and non-negative.", businessId.ToString());
            if (economy.ResourceType == (int)AbilityKit.Demo.Moba.Components.ResourceType.Hp &&
                (economy.UseResolvedResourceCost || economy.ResourceAmount > 0f))
                report.Error(Source, path + ".resourceType", "health costs require a health commit, not a resource debit.", businessId.ToString());
            if (economy.ChargeCost < 0)
                report.Error(Source, path + ".chargeCost", "charge cost is negative.", businessId.ToString());
            if (economy.MaxCharges <= 0)
                report.Error(Source, path + ".maxCharges", "max charges must be positive.", businessId.ToString());
            if (economy.ChargeRecoveryMs < 0)
                report.Error(Source, path + ".chargeRecoveryMs", "charge recovery is negative.", businessId.ToString());
            if (economy.MaxCharges > 1 && economy.ChargeRecoveryMs <= 0)
                report.Error(Source, path + ".chargeRecoveryMs", "multi-charge skills require a positive recovery duration.", businessId.ToString());
            if (economy.SkillCooldownMs < 0 || economy.SharedCooldownMs < 0 || economy.GlobalCooldownMs < 0)
                report.Error(Source, path, "cooldown durations cannot be negative.", businessId.ToString());
            if (economy.SharedCooldownMs > 0 && string.IsNullOrWhiteSpace(economy.CooldownGroup))
                report.Error(Source, path + ".cooldownGroup", "shared cooldown requires a group id.", businessId.ToString());
            if ((SkillEconomyOperation)economy.Operation == SkillEconomyOperation.ConsumeResource &&
                !economy.UseResolvedResourceCost && economy.ResourceAmount <= 0f)
                report.Error(Source, path + ".resourceAmount", "resource consumption requires a positive amount.", businessId.ToString());
        }

        private static void ValidateAwaitEventPhase(
            MobaEventSubscriptionRegistry eventRegistry,
            MobaRuntimeValidationReport report,
            SkillAwaitEventPhaseDTO wait,
            string path,
            int businessId)
        {
            if (wait == null)
            {
                report.Error(Source, path, "awaitEvent phase has no config.", businessId.ToString());
                return;
            }

            if (string.IsNullOrWhiteSpace(wait.EventId))
            {
                report.Error(Source, path + ".eventId", "event id is required.", businessId.ToString());
            }
            else if (eventRegistry == null)
            {
                report.Warning(
                    Source,
                    path + ".eventId",
                    "MobaEventSubscriptionRegistry is not resolved; await event registration cannot be checked.",
                    businessId.ToString(),
                    code: "moba.skill.configuration.await_event_registry_missing",
                    category: MobaRuntimeValidationCategory.Config,
                    businessNumericId: businessId);
            }
            else if (!eventRegistry.TryGetArgsType(wait.EventId, out _))
            {
                report.Error(
                    Source,
                    path + ".eventId",
                    $"await event is not registered in MobaEventSubscriptionRegistry. eventId={wait.EventId}",
                    businessId.ToString(),
                    code: "moba.skill.configuration.await_event_unregistered",
                    category: MobaRuntimeValidationCategory.Config,
                    businessNumericId: businessId);
            }
            else if (MobaTriggerEventCatalog.TryGetPublication(wait.EventId, out var publication) &&
                     publication == MobaTriggerPublication.TypedOnly)
            {
                report.Error(
                    Source,
                    path + ".eventId",
                    $"await event is declared as typed-only and cannot be received by the object channel. eventId={wait.EventId}",
                    businessId.ToString(),
                    code: "moba.skill.configuration.await_event_typed_only",
                    category: MobaRuntimeValidationCategory.Config,
                    businessNumericId: businessId);
            }
            if (wait.TimeoutMs < 0) report.Error(Source, path + ".timeoutMs", "event wait timeout is negative.", businessId.ToString());
            else if (wait.TimeoutMs == 0) report.Warning(Source, path + ".timeoutMs", "event wait has no timeout and can keep the skill runtime alive indefinitely.", businessId.ToString());
            var filters = wait.Filters;
            if (filters != null)
            {
                for (var i = 0; i < filters.Length; i++)
                {
                    var filter = filters[i];
                    var filterPath = $"{path}.filters[{i}]";
                    if (filter == null)
                    {
                        report.Error(Source, filterPath, "event filter is null.", businessId.ToString());
                        continue;
                    }
                    if (filter.FieldId <= 0) report.Error(Source, filterPath + ".fieldId", "payload field id must be positive.", businessId.ToString());
                    var dynamicValues = (filter.UseCasterActorId ? 1 : 0) + (filter.UseTargetActorId ? 1 : 0) + (filter.UseSkillId ? 1 : 0);
                    if (dynamicValues > 1) report.Error(Source, filterPath, "event filter can use only one contextual expected value.", businessId.ToString());
                }
            }

            var captures = wait.Captures;
            if (captures == null) return;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < captures.Length; i++)
            {
                var capture = captures[i];
                var capturePath = $"{path}.captures[{i}]";
                if (capture == null)
                {
                    report.Error(Source, capturePath, "event capture is null.", businessId.ToString());
                    continue;
                }
                if (capture.FieldId <= 0) report.Error(Source, capturePath + ".fieldId", "payload field id must be positive.", businessId.ToString());
                if (string.IsNullOrWhiteSpace(capture.Key))
                    report.Error(Source, capturePath + ".key", "capture Blackboard key is required.", businessId.ToString());
                else if (!keys.Add(capture.Scope + ":" + capture.Key.Trim()))
                    report.Error(Source, capturePath + ".key", "capture Blackboard key is duplicated in the same scope.", businessId.ToString());
                if (!Enum.IsDefined(typeof(SkillEventCaptureScope), capture.Scope))
                    report.Error(Source, capturePath + ".scope", "capture scope is not recognized.", businessId.ToString());
                if (!Enum.IsDefined(typeof(SkillEventCaptureValueType), capture.ValueType))
                    report.Error(Source, capturePath + ".valueType", "capture value type is not recognized.", businessId.ToString());
            }
        }

        private static void ValidateDerivedSkillPhase(
            MobaConfigDatabase config,
            MobaRuntimeValidationReport report,
            SkillDerivedSkillPhaseDTO derived,
            string path,
            int businessId)
        {
            if (derived == null)
            {
                report.Error(Source, path, "derived skill phase has no config.", businessId.ToString());
                return;
            }
            RequiredRef(Ref<SkillMO>(config.TryGetSkill), derived.SkillId, report, path + ".skillId", "derived skill", businessId);
            if (derived.SkillId == businessId)
                report.Error(Source, path + ".skillId", "a skill cannot directly derive itself.", businessId.ToString());
            if (derived.MaxDepth < 1 || derived.MaxDepth > 16)
                report.Error(Source, path + ".maxDepth", "derived skill max depth must be in range [1, 16].", businessId.ToString());
        }

        private static long CountExpandedPhases(IReadOnlyList<SkillPhaseDTO> phases, long stopAfter)
        {
            if (phases == null) return 0;
            long count = 0;
            for (var i = 0; i < phases.Count && count < stopAfter; i++)
                count = SaturatingAdd(count, CountExpandedPhase(phases[i], stopAfter), stopAfter);
            return count;
        }

        private static long CountExpandedPhase(SkillPhaseDTO phase, long stopAfter)
        {
            if (phase == null) return 1;
            long descendants = 0;
            var type = (SkillPhaseType)phase.Type;
            if (type == SkillPhaseType.Sequence || type == SkillPhaseType.Parallel || type == SkillPhaseType.Race)
                descendants = CountExpandedPhases(phase.Children, stopAfter);
            else if (type == SkillPhaseType.Repeat && phase.Repeat?.Phase != null)
            {
                var child = CountExpandedPhase(phase.Repeat.Phase, stopAfter);
                var repeat = Math.Max(0, phase.Repeat.RepeatCount);
                descendants = child > 0 && repeat > stopAfter / child ? stopAfter : child * repeat;
            }
            return SaturatingAdd(1, descendants, stopAfter);
        }

        private static long SaturatingAdd(long left, long right, long maximum)
        {
            if (left >= maximum || right >= maximum || left > maximum - right) return maximum;
            return left + right;
        }

        private static void ValidateDerivedSkillGraph(MobaConfigDatabase config, MobaRuntimeValidationReport report)
        {
            var graph = new Dictionary<int, HashSet<int>>();
            foreach (var skill in All<SkillMO>(config))
            {
                if (skill == null) continue;
                var dependencies = new HashSet<int>();
                if (skill.CastFlowId > 0 && config.TryGetSkillFlow(skill.CastFlowId, out var castFlow) && castFlow != null)
                    CollectDerivedSkillIds(castFlow.Phases, dependencies);
                if (skill.PreCastFlowId > 0 && config.TryGetSkillFlow(skill.PreCastFlowId, out var preFlow) && preFlow != null)
                    CollectDerivedSkillIds(preFlow.Phases, dependencies);
                graph[skill.Id] = dependencies;
            }

            var states = new Dictionary<int, byte>();
            var stack = new List<int>();
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var skillId in graph.Keys)
                VisitDerivedSkill(skillId, graph, states, stack, reported, report);
        }

        private static void CollectDerivedSkillIds(IReadOnlyList<SkillPhaseDTO> phases, HashSet<int> result)
        {
            if (phases == null) return;
            for (var i = 0; i < phases.Count; i++) CollectDerivedSkillIds(phases[i], result);
        }

        private static void CollectDerivedSkillIds(SkillPhaseDTO phase, HashSet<int> result)
        {
            if (phase == null) return;
            if ((SkillPhaseType)phase.Type == SkillPhaseType.DerivedSkill && phase.DerivedSkill?.SkillId > 0)
                result.Add(phase.DerivedSkill.SkillId);
            CollectDerivedSkillIds(phase.Children, result);
            if (phase.Repeat?.Phase != null) CollectDerivedSkillIds(phase.Repeat.Phase, result);
        }

        private static void VisitDerivedSkill(
            int skillId,
            Dictionary<int, HashSet<int>> graph,
            Dictionary<int, byte> states,
            List<int> stack,
            HashSet<string> reported,
            MobaRuntimeValidationReport report)
        {
            if (states.TryGetValue(skillId, out var state) && state == 2) return;
            if (state == 1)
            {
                var start = stack.IndexOf(skillId);
                if (start < 0) start = 0;
                var cycle = new List<int>();
                for (var i = start; i < stack.Count; i++) cycle.Add(stack[i]);
                cycle.Add(skillId);
                var signature = string.Join("->", cycle);
                if (reported.Add(signature))
                    report.Error(Source, $"skill.{skillId}.derivedSkillGraph", $"derived skill cycle detected: {signature}.", skillId.ToString());
                return;
            }

            states[skillId] = 1;
            stack.Add(skillId);
            if (graph.TryGetValue(skillId, out var dependencies))
                foreach (var dependency in dependencies)
                    if (graph.ContainsKey(dependency)) VisitDerivedSkill(dependency, graph, states, stack, reported, report);
            stack.RemoveAt(stack.Count - 1);
            states[skillId] = 2;
        }

        private static void ValidateWindowPhase(MobaRuntimeValidationReport report, SkillWindowPhaseDTO window, string path, int businessId)
        {
            if (window == null)
            {
                report.Error(Source, path, "window phase has no config.", businessId.ToString());
                return;
            }

            if (string.IsNullOrWhiteSpace(window.WindowId)) report.Error(Source, path + ".windowId", "window id is required.", businessId.ToString());
            if (!Enum.IsDefined(typeof(SkillWindowKind), window.Kind)) report.Error(Source, path + ".kind", "window kind is not recognized.", businessId.ToString());
            if (window.DurationMs < 0) report.Error(Source, path + ".durationMs", "window duration is negative.", businessId.ToString());
            if ((SkillWindowKind)window.Kind == SkillWindowKind.Timed && window.DurationMs <= 0)
                report.Error(Source, path + ".durationMs", "timed window duration must be positive.", businessId.ToString());
            if (window.ChannelIntervalMs < 0) report.Error(Source, path + ".channelIntervalMs", "channel interval is negative.", businessId.ToString());
            if ((SkillWindowKind)window.Kind == SkillWindowKind.Channel && window.ChannelIntervalMs <= 0)
                report.Error(Source, path + ".channelIntervalMs", "channel window interval must be positive.", businessId.ToString());

            var thresholds = window.ChargeTierThresholdMs;
            if (thresholds != null)
            {
                var previous = -1;
                for (var i = 0; i < thresholds.Length; i++)
                {
                    if (thresholds[i] < 0 || thresholds[i] <= previous)
                        report.Error(Source, $"{path}.chargeTierThresholdMs[{i}]", "charge thresholds must be non-negative and strictly ascending.", businessId.ToString());
                    previous = thresholds[i];
                }
            }
        }

        private static void ValidateTimelinePhase(MobaRuntimeValidationReport report, SkillTimelinePhaseDTO timeline, string path, int businessId)
        {
            if (timeline == null)
            {
                report.Warning(Source, path, "timeline phase has no timeline config.", businessId.ToString());
                return;
            }

            if (timeline.DurationMs < 0)
            {
                report.Warning(Source, path + ".durationMs", "timeline duration is negative.", businessId.ToString());
            }
        }

        private static void ValidateSkillPhaseTriggerRefs(TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report,
            SkillPhaseDTO phase, string path, int businessId)
        {
            foreach (var field in MobaSkillFlowTriggerReferences.ReadPhase(phase))
            {
                if (field.TimelineEvent is not { } item)
                {
                    ValidateTriggerRefs(triggers, field.Ids, report, path + "." + field.Path(camelCase: true), businessId,
                        TriggerPlanScope.Global);
                    continue;
                }

                var itemPath = path + "." + field.OwnerPath(camelCase: true);
                if (item.RequestCastAction)
                {
                    if (field.TimelineIndex != 0 || item.AtMs < 0 || item.AtMs >= phase.Timeline.DurationMs || item.EffectId != 0)
                        report.Error(Source, itemPath, "Cast action request must be the first and only request, within the timeline duration.", businessId.ToString());
                    continue;
                }
                if (item.AtMs < 0) report.Warning(Source, itemPath + ".atMs", "timeline event time is negative.", businessId.ToString());
                RequiredTriggerRef(
                    triggers,
                    item.EffectId,
                    report,
                    path + "." + field.Path(camelCase: true),
                    businessId,
                    TriggerPlanScope.Global);
            }
        }

        private static void ValidateTableTriggerRefs<TRow>(MobaTableTriggerReferenceCatalog.Table<TRow> table, TRow row,
            TriggerPlanJsonDatabase triggers, MobaRuntimeValidationReport report, string path, int businessId) where TRow : class
        {
            table.VisitRow(row, (field, ids) =>
            {
                var fieldPath = path + "." + field.PathSegment;
                if (field.IsSingle) RequiredTriggerRef(triggers, ids[0], report, fieldPath, businessId, field.Scope);
                else ValidateTriggerRefs(triggers, ids, report, fieldPath, businessId, field.Scope);
            });
        }

        private static void ValidateTriggerRefs(TriggerPlanJsonDatabase triggers, IReadOnlyList<int> ids, MobaRuntimeValidationReport report, string path, int businessId, TriggerPlanScope? expectedScope = null)
        {
            if (ids == null || ids.Count == 0) return;
            var seen = new HashSet<int>();
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] > 0 && !seen.Add(ids[i]))
                {
                    report.Error(
                        Source,
                        $"{path}[{i}]",
                        $"trigger id '{ids[i]}' is duplicated in the same execution list; use one trigger or an explicit repeat phase.",
                        businessId.ToString(),
                        code: "moba.skill.contract.duplicate_trigger_reference",
                        category: MobaRuntimeValidationCategory.Skill,
                        businessNumericId: businessId);
                }
                RequiredTriggerRef(triggers, ids[i], report, $"{path}[{i}]", businessId, expectedScope);
            }
        }

        private static void RequiredTriggerRef(TriggerPlanJsonDatabase triggers, int id, MobaRuntimeValidationReport report, string path, int businessId, TriggerPlanScope? expectedScope = null)
        {
            if (id <= 0)
            {
                report.Error(Source, path, "trigger id is empty.", businessId.ToString());
                return;
            }

            if (triggers == null)
            {
                report.Warning(Source, path, "TriggerPlanJsonDatabase is not resolved; trigger reference cannot be checked.", businessId.ToString());
                return;
            }

            if (!triggers.TryGetRecordByTriggerId(id, out var record))
            {
                report.Error(Source, path, $"trigger id '{id}' does not exist.", businessId.ToString());
                return;
            }

            if (expectedScope.HasValue && record.Scope != expectedScope.Value)
            {
                report.Error(
                    Source,
                    path,
                    $"trigger id '{id}' scope is {record.Scope}; expected {expectedScope.Value}.",
                    businessId.ToString(),
                    code: "moba.skill.contract.invalid_trigger_scope",
                    category: MobaRuntimeValidationCategory.Skill,
                    businessNumericId: businessId);
            }
        }

        private static void ValidateRefs<T>(TryGetRef<T> tryGet, IReadOnlyList<int> ids, MobaRuntimeValidationReport report, string path, string label, int businessId) where T : class
        {
            if (ids == null || ids.Count == 0) return;
            for (int i = 0; i < ids.Count; i++)
            {
                RequiredRef(tryGet, ids[i], report, $"{path}[{i}]", label, businessId);
            }
        }

        private static void RequiredRef<T>(TryGetRef<T> tryGet, int id, MobaRuntimeValidationReport report, string path, string label, int businessId) where T : class
        {
            if (id <= 0)
            {
                report.Error(Source, path, label + " id is empty.", businessId.ToString());
                return;
            }

            if (tryGet == null || !tryGet(id, out var value) || value == null)
            {
                report.Error(Source, path, $"{label} id '{id}' does not exist.", businessId.ToString());
            }
        }

        private static void OptionalRef<T>(TryGetRef<T> tryGet, int id, MobaRuntimeValidationReport report, string path, string label, int businessId) where T : class
        {
            if (id <= 0) return;

            if (tryGet == null || !tryGet(id, out var value) || value == null)
            {
                report.Error(Source, path, $"{label} id '{id}' does not exist.", businessId.ToString());
            }
        }

        private static IEnumerable<T> All<T>(MobaConfigDatabase config) where T : class
        {
            if (config == null) return Array.Empty<T>();
            var table = config.GetTable<T>();
            return table != null ? table.All() : Array.Empty<T>();
        }

        private static bool TryGetTableRef<T>(MobaConfigDatabase config, int id, out T value) where T : class
        {
            value = null;
            if (config == null) return false;

            var table = config.GetTable<T>();
            return table != null && table.TryGet(id, out value);
        }

        private static void WarnEmptyName(string name, MobaRuntimeValidationReport report, string path, int businessId)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                report.Warning(Source, path, "template name is empty.", businessId.ToString());
            }
        }

        private static TryGetRef<T> Ref<T>(TryGetRef<T> tryGet) where T : class
        {
            return tryGet;
        }

        private delegate bool TryGetRef<T>(int id, out T value) where T : class;
    }
}

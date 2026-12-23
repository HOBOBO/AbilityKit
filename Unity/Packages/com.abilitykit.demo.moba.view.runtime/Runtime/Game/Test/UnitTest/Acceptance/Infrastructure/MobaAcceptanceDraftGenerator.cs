using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using UnityEngine;

namespace AbilityKit.Game.Test.UnitTest
{
    public static class MobaAcceptanceDraftGenerator
    {
        public const string GeneratedFrom = "config-draft-generator-v3";

        public static MobaAcceptanceExpectation GenerateContractDraftForSkill(
            int skillId,
            MobaConfigDatabase configs,
            TriggerPlanJsonDatabase plans,
            string caseIdSuffix = "contract_draft")
        {
            if (!configs.TryGetSkill(skillId, out var skill)) throw new InvalidOperationException("Skill entry missing for skill " + skillId + ".");
            if (skill.CastFlowId <= 0) throw new InvalidOperationException("CastFlowId is not configured for skill " + skillId + ".");

            if (!configs.TryGetSkillFlow(skill.CastFlowId, out var flow))
            {
                throw new InvalidOperationException("Skill flow " + skill.CastFlowId + " referenced by skill " + skillId + " is missing.");
            }

            var effectIds = new List<int>();
            var directTriggerIds = new List<int>();
            foreach (var reference in EnumerateReferences(flow.Phases))
            {
                RequireGlobalPlan(plans, skillId, reference.Id);
                AddUniquePositive(reference.Entry == MobaTriggerEntryKind.SkillTimeline ? effectIds : directTriggerIds, reference.Id);
            }
            if (effectIds.Count == 0 && directTriggerIds.Count == 0)
            {
                throw new InvalidOperationException("No effect or trigger references configured for skill " + skillId + ".");
            }

            var expectedActions = new List<MobaAcceptanceActionExpectation>();
            var mustContain = new List<MobaAcceptanceTraceExpectation>
            {
                new MobaAcceptanceTraceExpectation { kind = "SkillCast", configId = skillId, minCount = 1 }
            };
            var relationships = new List<MobaAcceptanceRelationshipExpectation>();
            var effectContracts = new List<MobaAcceptanceEffectExpectation>();
            var loadedTriggerIds = new List<int>();
            MobaAcceptanceProjectileExpectation primaryProjectile = null;

            var actionNames = new PlanActionModuleRegistry().Descriptors.ToDictionary(
                descriptor => TriggeringConstants.GetActionId(descriptor.ActionName).Value,
                descriptor => descriptor.ActionName);
            for (var i = 0; i < effectIds.Count; i++)
            {
                LoadTriggerContracts(
                    effectIds[i],
                    effectIds[i],
                    plans,
                    actionNames,
                    expectedActions,
                    mustContain,
                    relationships,
                    effectContracts,
                    loadedTriggerIds,
                    ref primaryProjectile);
            }

            for (var i = 0; i < directTriggerIds.Count; i++)
            {
                LoadTriggerContracts(
                    0,
                    directTriggerIds[i],
                    plans,
                    actionNames,
                    expectedActions,
                    mustContain,
                    relationships,
                    effectContracts,
                    loadedTriggerIds,
                    ref primaryProjectile);
            }

            var primaryContract = FindPrimaryContract(effectContracts);
            return new MobaAcceptanceExpectation
            {
                caseId = "skill_" + skillId + "_" + caseIdSuffix,
                description = "Static candidate acceptance draft for skill " + skillId + "; review conditional branches and runtime outcomes before promotion.",
                worldId = "skill_" + skillId + "_draft_world",
                tickRate = 30,
                accelerated = true,
                category = "draft",
                tags = new[] { "generated", "contract-draft" },
                generatedFrom = GeneratedFrom,
                input = new MobaAcceptanceInputExpectation
                {
                    playerId = "p1",
                    slot = 1,
                    phase = "Press"
                },
                config = new MobaAcceptanceConfigExpectation
                {
                    skillId = skillId,
                    castFlowId = skill.CastFlowId,
                    effectId = primaryContract.effectId,
                    triggerId = primaryContract.triggerId,
                    effectIds = effectIds.ToArray(),
                    triggerIds = loadedTriggerIds.ToArray(),
                    effects = effectContracts.ToArray(),
                    expectedActions = expectedActions.ToArray(),
                    expectedProjectile = primaryProjectile
                },
                mustContain = mustContain.ToArray(),
                mustNotContain = Array.Empty<MobaAcceptanceTraceExpectation>(),
                relationships = relationships.ToArray()
            };
        }

        public static string ExportContractDraftForSkill(
            int skillId,
            MobaConfigDatabase configs,
            TriggerPlanJsonDatabase plans,
            string outputDirectory,
            string caseIdSuffix = "contract_draft")
        {
            var draft = GenerateContractDraftForSkill(skillId, configs, plans, caseIdSuffix);
            return ExportContractDraft(draft, outputDirectory);
        }

        public static string ExportContractDraft(MobaAcceptanceExpectation draft, string outputDirectory)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (string.IsNullOrWhiteSpace(outputDirectory)) throw new ArgumentException("Output directory is required.", nameof(outputDirectory));

            var resolvedOutputDirectory = MobaAcceptanceRunner.ResolveProjectRelativePath(outputDirectory);
            Directory.CreateDirectory(resolvedOutputDirectory);
            var fileName = SanitizeFileName(string.IsNullOrWhiteSpace(draft.caseId) ? "contract_draft" : draft.caseId) + ".expected.json";
            var outputPath = Path.Combine(resolvedOutputDirectory, fileName);
            File.WriteAllText(outputPath, JsonUtility.ToJson(draft, true));
            return outputPath;
        }

        internal static int[] FindTimelineEffectSkillIds(MobaConfigDatabase configs, TriggerPlanJsonDatabase plans)
        {
            var result = new List<int>();
            foreach (var skill in configs.GetAllSkills())
            {
                if (skill.CastFlowId <= 0) continue;
                if (!configs.TryGetSkillFlow(skill.CastFlowId, out var flow))
                    throw new InvalidOperationException($"Skill {skill.Id} references missing flow {skill.CastFlowId}.");
                var hasTimeline = false;
                foreach (var reference in EnumerateReferences(flow.Phases))
                {
                    if (reference.Entry != MobaTriggerEntryKind.SkillTimeline) continue;
                    RequireGlobalPlan(plans, skill.Id, reference.Id);
                    hasTimeline = true;
                }
                if (hasTimeline) result.Add(skill.Id);
            }
            result.Sort();
            return result.ToArray();
        }

        private static IEnumerable<(int Id, MobaTriggerEntryKind Entry)> EnumerateReferences(IReadOnlyList<SkillPhaseDTO> phases)
        {
            if (phases == null) yield break;
            foreach (var phase in phases)
            {
                if (phase == null) continue;
                foreach (var field in MobaSkillFlowTriggerReferences.ReadPhase(phase))
                {
                    if (field.Entry == MobaTriggerEntryKind.Unknown) continue;
                    if (field.TimelineEvent != null) yield return (field.TimelineEvent.EffectId, field.Entry);
                    else if (field.Ids != null)
                        foreach (var id in field.Ids) yield return (id, field.Entry);
                }
                if (MobaSkillFlowTriggerReferences.UsesChildList((SkillPhaseType)phase.Type))
                    foreach (var reference in EnumerateReferences(phase.Children)) yield return reference;
                if (phase.Type == (int)SkillPhaseType.Repeat && phase.Repeat?.Phase != null)
                    foreach (var reference in EnumerateReferences(new[] { phase.Repeat.Phase })) yield return reference;
            }
        }

        private static void RequireGlobalPlan(TriggerPlanJsonDatabase plans, int skillId, int triggerId)
        {
            if (triggerId <= 0 || !plans.TryGetRecordByTriggerId(triggerId, out var record))
                throw new InvalidOperationException($"Skill {skillId} references missing trigger plan {triggerId}.");
            if (record.Scope != TriggerPlanScope.Global)
                throw new InvalidOperationException($"Skill {skillId} requires global trigger plan {triggerId}, but found {record.Scope}.");
        }

        private static void LoadTriggerContracts(
            int effectId,
            int triggerId,
            TriggerPlanJsonDatabase plans,
            IReadOnlyDictionary<int, string> actionNames,
            List<MobaAcceptanceActionExpectation> allActions,
            List<MobaAcceptanceTraceExpectation> mustContain,
            List<MobaAcceptanceRelationshipExpectation> relationships,
            List<MobaAcceptanceEffectExpectation> contracts,
            List<int> loadedTriggerIds,
            ref MobaAcceptanceProjectileExpectation primaryProjectile)
        {
            if (!plans.TryGetRecordByTriggerId(triggerId, out var record))
                throw new InvalidOperationException($"Missing trigger plan {triggerId}.");
            AddUniquePositive(loadedTriggerIds, record.TriggerId);
            var actions = new List<MobaAcceptanceActionExpectation>();
            MobaAcceptanceProjectileExpectation projectile = null;
            if (effectId > 0) AddUniqueTrace(mustContain, "EffectExecution", effectId, 0);
            foreach (var leaf in MobaEffectiveTriggerActions.Enumerate(record, $"trigger/{triggerId}"))
            {
                var action = leaf.Action;
                var id = action.Id.Value;
                if (!actionNames.TryGetValue(id, out var type))
                    throw new InvalidOperationException($"Unknown action {id} at {leaf.Path}.");
                var expectation = new MobaAcceptanceActionExpectation { actionId = id, type = type };
                actions.Add(expectation);
                allActions.Add(expectation);
                if (effectId > 0)
                {
                    AddUniqueTrace(mustContain, "EffectAction", id, effectId);
                    AddRelationship(relationships, effectId, "EffectAction", id);
                    AddSemanticExpectations(action, effectId, mustContain, relationships, ref projectile);
                }
            }
            contracts.Add(new MobaAcceptanceEffectExpectation
            {
                effectId = effectId,
                triggerId = record.TriggerId,
                expectedActions = actions.ToArray(),
                expectedProjectile = projectile
            });
            if (primaryProjectile == null && projectile != null) primaryProjectile = projectile;
        }

        private static void AddSemanticExpectations(
            ActionCallPlan action,
            int effectId,
            List<MobaAcceptanceTraceExpectation> mustContain,
            List<MobaAcceptanceRelationshipExpectation> relationships,
            ref MobaAcceptanceProjectileExpectation projectile)
        {
            foreach (var candidate in MobaStaticPlanReader.EnumerateTraceCandidates(action))
            {
                var kind = candidate.Kind.ToString();
                AddUniqueTrace(mustContain, kind, candidate.ConfigId, effectId);
                AddRelationship(relationships, effectId, kind, candidate.ConfigId);
                if (candidate.Kind == MobaExecutionKind.ProjectileLaunch && candidate.RelatedId > 0)
                    projectile = new MobaAcceptanceProjectileExpectation { launcherId = candidate.RelatedId, projectileId = candidate.ConfigId };
            }
        }

        private static MobaAcceptanceEffectExpectation FindPrimaryContract(List<MobaAcceptanceEffectExpectation> contracts)
        {
            for (var i = 0; i < contracts.Count; i++)
            {
                if (contracts[i].effectId > 0) return contracts[i];
            }

            return contracts[0];
        }

        private static void AddUniqueTrace(List<MobaAcceptanceTraceExpectation> traces, string kind, int configId, int underEffectId)
        {
            for (var i = 0; i < traces.Count; i++)
            {
                if (traces[i].kind == kind && traces[i].configId == configId && traces[i].underEffectId == underEffectId) return;
            }

            traces.Add(new MobaAcceptanceTraceExpectation { kind = kind, configId = configId, underEffectId = underEffectId, minCount = 1 });
        }

        private static void AddRelationship(
            List<MobaAcceptanceRelationshipExpectation> relationships,
            int effectId,
            string childKind,
            int childConfigId)
        {
            if (effectId <= 0) return;
            for (var i = 0; i < relationships.Count; i++)
            {
                var item = relationships[i];
                if (item.parentConfigId == effectId && item.childKind == childKind && item.childConfigId == childConfigId) return;
            }

            relationships.Add(new MobaAcceptanceRelationshipExpectation
            {
                parentKind = "EffectExecution",
                parentConfigId = effectId,
                childKind = childKind,
                childConfigId = childConfigId
            });
        }

        private static void AddUniquePositive(List<int> values, int value)
        {
            if (value > 0 && !values.Contains(value)) values.Add(value);
        }

        private static string SanitizeFileName(string value)
        {
            var chars = value == null ? Array.Empty<char>() : value.ToCharArray();
            var filtered = new List<char>(chars.Length);
            for (var i = 0; i < chars.Length; i++)
            {
                var ch = chars[i];
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.') filtered.Add(ch);
            }

            return filtered.Count > 0 ? new string(filtered.ToArray()) : "contract_draft";
        }

    }
}

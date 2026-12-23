using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using NUnit.Framework;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class MobaAcceptanceDraftGeneratorTests : MobaAcceptanceTestBase
    {
        [Test]
        public void DraftGenerator_ShouldGenerateProjectileContractDraft()
        {
            var (configs, plans) = LoadPublishedContent();
            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(
                10020101,
                configs, plans);

            Assert.AreEqual(10020101, draft.config.skillId);
            Assert.AreEqual(10020101, draft.config.castFlowId);
            Assert.AreEqual(10020101, draft.config.effectId);
            Assert.AreEqual(10020101, draft.config.triggerId);
            Assert.AreEqual("draft", draft.category);
            Assert.AreEqual(MobaAcceptanceDraftGenerator.GeneratedFrom, draft.generatedFrom);
            Assert.IsNotNull(draft.config.expectedProjectile);
            Assert.IsTrue(draft.mustContain != null && draft.mustContain.Length >= 3);
            Assert.IsTrue(draft.relationships != null && draft.relationships.Length >= 2);
        }

        [Test]
        public void DraftGenerator_ShouldGenerateBuffContractDraft()
        {
            var (configs, plans) = LoadPublishedContent();
            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(
                10010101,
                configs, plans);

            Assert.AreEqual(10010101, draft.config.skillId);
            Assert.AreEqual(10010901, draft.config.effectId);
            Assert.AreEqual(10010901, draft.config.triggerId);
            CollectionAssert.AreEqual(new[] { 10010901, 10010101 }, draft.config.effectIds);
            CollectionAssert.AreEqual(new[] { 10010901, 10010101, 900101011, 900101012 }, draft.config.triggerIds);
            Assert.AreEqual("draft", draft.category);
            Assert.AreEqual(MobaAcceptanceDraftGenerator.GeneratedFrom, draft.generatedFrom);
            Assert.IsTrue(draft.mustContain != null && draft.mustContain.Length >= 3);
            Assert.IsTrue(draft.relationships != null && draft.relationships.Length >= 2);
            Assert.IsTrue(ContainsTrace(draft, "BuffApply", 10010000));
        }

        [Test]
        public void DraftGenerator_ShouldResolveNonEqualCastFlowAndAggregateNestedEffects()
        {
            var configs = CreateConfigs(
                "[{\"Id\":7101,\"CastFlowId\":7201},{\"Id\":7102,\"CastFlowId\":7201},{\"Id\":7103,\"CastFlowId\":7202}]",
                "[{\"Id\":7201,\"Phases\":["
                + "{\"Type\":10,\"Children\":[{\"Type\":2,\"Timeline\":{\"Events\":[{\"EffectId\":7301},{\"EffectId\":7302}]}}]},"
                + "{\"Type\":12,\"Repeat\":{\"RepeatCount\":2,\"Phase\":{\"Type\":2,\"Timeline\":{\"Events\":[{\"EffectId\":7303}]}}}},"
                + "{\"Type\":4,\"RulePlan\":{\"TriggerIds\":[7304]},\"Timeline\":{\"Events\":[{\"EffectId\":9999}]}}"
                + "]},{\"Id\":7202,\"Phases\":[{\"Type\":4,\"RulePlan\":{\"TriggerIds\":[7304]}}]}]");
            var plans = CreatePlans(
                Plan(7301, Action("add_buff", "\"buff_ids\":{\"Kind\":\"Const\",\"ConstValue\":901},\"buff_ids_1\":{\"Kind\":\"Const\",\"ConstValue\":903}")),
                Plan(7302, Action("spawn_area", "\"area_id\":{\"Kind\":\"Const\",\"ConstValue\":902}")),
                Plan(7303, Action("debug_log")),
                Plan(7304));

            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(
                7101,
                configs, plans);

            Assert.AreEqual(7201, draft.config.castFlowId);
            CollectionAssert.AreEqual(new[] { 7301, 7302, 7303 }, draft.config.effectIds);
            CollectionAssert.AreEqual(new[] { 7301, 7302, 7303, 7304 }, draft.config.triggerIds);
            Assert.AreEqual(4, draft.config.effects.Length);
            Assert.AreEqual(7301, draft.config.triggerId);
            Assert.AreEqual(0, draft.config.effects[3].expectedActions.Length);
            Assert.IsTrue(ContainsTrace(draft, "EffectExecution", 7303));
            Assert.IsTrue(ContainsTrace(draft, "AreaSpawn", 902));
            Assert.IsTrue(ContainsTrace(draft, "BuffApply", 901));
            Assert.IsTrue(ContainsTrace(draft, "BuffApply", 903));
            CollectionAssert.AreEqual(new[] { 7101, 7102 }, MobaAcceptanceDraftGenerator.FindTimelineEffectSkillIds(configs, plans));
            var directOnly = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(7103, configs, plans);
            CollectionAssert.IsEmpty(directOnly.config.effectIds);
            CollectionAssert.AreEqual(new[] { 7304 }, directOnly.config.triggerIds);
        }

        [Test]
        public void DraftGenerator_UsesEffectiveExecutionRootAndSkipsDynamicIds()
        {
            var configs = SingleEffectConfigs();
            var plans = CreatePlans(Plan(7301, Action("debug_log")));
            var treeAction = Action("add_buff", "\"buff_ids\":{\"Kind\":\"PayloadField\",\"FieldId\":1,\"HasFallback\":true,\"FallbackValue\":901}");
            var overlay = CreatePlans("{\"TriggerId\":7301,\"Actions\":[" + Action("spawn_area", "\"area_id\":{\"Kind\":\"Const\",\"ConstValue\":902}")
                + "],\"ExecutionRoot\":{\"Kind\":\"Sequence\",\"Children\":[{\"Kind\":\"Action\",\"Action\":" + treeAction + "}]}}");
            plans.MergeFrom(overlay, replaceExisting: true);

            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(7101, configs, plans);
            CollectionAssert.AreEqual(new[] { TriggeringConstants.AddBuffId.Value }, draft.config.expectedActions.Select(action => action.actionId));
            Assert.That(draft.config.expectedActions[0].type, Is.EqualTo("add_buff"));
            Assert.That(draft.mustContain.Any(trace => trace.kind == "BuffApply" || trace.kind == "AreaSpawn"), Is.False);
        }

        [Test]
        public void DraftGenerator_UsesSchemaAliasesAndRejectsAmbiguousScalarIds()
        {
            var plans = CreatePlans(Plan(7301,
                Action("add_buff", "\"ids_0\":{\"Kind\":\"Const\",\"ConstValue\":901},\"ids_1\":{\"Kind\":\"Const\",\"ConstValue\":902}"),
                Action("spawn_area", "\"id\":{\"Kind\":\"Const\",\"ConstValue\":903}"),
                Action("remove_buff", "\"id\":{\"Kind\":\"Const\",\"ConstValue\":904},\"buff_id\":{\"Kind\":\"PayloadField\",\"FieldId\":1}"),
                Action("shoot_projectile", "\"projectile\":{\"Kind\":\"Const\",\"ConstValue\":905},\"projectile_id\":{\"Kind\":\"Const\",\"ConstValue\":906},\"launcher\":{\"Kind\":\"Const\",\"ConstValue\":907}"),
                Action("play_presentation", "\"template_id\":{\"Kind\":\"Const\",\"ConstValue\":908}"),
                Action("play_presentation", "\"id\":{\"Kind\":\"Const\",\"ConstValue\":909},\"stop\":{\"Kind\":\"Const\",\"ConstValue\":1}"),
                Action("play_presentation", "\"id\":{\"Kind\":\"Const\",\"ConstValue\":910},\"stop\":{\"Kind\":\"PayloadField\",\"FieldId\":1}")));

            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(7101, SingleEffectConfigs(), plans);
            Assert.IsTrue(ContainsTrace(draft, "BuffApply", 901));
            Assert.IsTrue(ContainsTrace(draft, "BuffApply", 902));
            Assert.IsTrue(ContainsTrace(draft, "AreaSpawn", 903));
            Assert.IsFalse(draft.mustContain.Any(trace => trace.kind == "BuffRemove"));
            Assert.IsNull(draft.config.expectedProjectile);
            Assert.IsTrue(ContainsTrace(draft, "PresentationPlay", 908));
            Assert.IsTrue(ContainsTrace(draft, "PresentationStop", 909));
            Assert.IsFalse(draft.mustContain.Any(trace => trace.configId == 910));
        }

        [Test]
        public void DraftGenerator_ProjectsDeclaredKindsAndRequiresStaticRelatedIds()
        {
            var plans = CreatePlans(Plan(7301,
                Action("remove_buff", "\"id\":{\"Kind\":\"Const\",\"ConstValue\":911}"),
                Action("spawn_summon", "\"summon_id\":{\"Kind\":\"Const\",\"ConstValue\":912}"),
                Action("give_damage", "\"reason_param\":{\"Kind\":\"Const\",\"ConstValue\":913}"),
                Action("take_damage", "\"reasonparam\":{\"Kind\":\"Const\",\"ConstValue\":914}"),
                Action("heal", "\"reason_param\":{\"Kind\":\"Const\",\"ConstValue\":915}"),
                Action("shoot_projectile", "\"projectile_id\":{\"Kind\":\"Const\",\"ConstValue\":916}"),
                Action("shoot_projectile", "\"projectile_id\":{\"Kind\":\"Const\",\"ConstValue\":917},\"launcher_id\":{\"Kind\":\"PayloadField\",\"FieldId\":1}"),
                Action("shoot_projectile", "\"projectile_id\":{\"Kind\":\"Const\",\"ConstValue\":918},\"launcher_id\":{\"Kind\":\"Const\",\"ConstValue\":919}"),
                Action("debug_log", "\"buff_id\":{\"Kind\":\"Const\",\"ConstValue\":920}")));

            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(7101, SingleEffectConfigs(), plans);
            foreach (var expected in new[] { ("BuffRemove", 911), ("SummonSpawn", 912), ("DamageAttack", 913),
                         ("DamageAttack", 914), ("DamageApply", 915), ("ProjectileLaunch", 918) })
            {
                Assert.That(ContainsTrace(draft, expected.Item1, expected.Item2), Is.True, expected.ToString());
                Assert.That(draft.relationships.Any(item => item.parentConfigId == 7301 && item.childKind == expected.Item1 && item.childConfigId == expected.Item2), Is.True);
            }
            Assert.That(draft.mustContain.Any(trace => new[] { 916, 917, 919, 920 }.Contains(trace.configId)), Is.False);
            Assert.That(draft.config.expectedProjectile.launcherId, Is.EqualTo(919));
            Assert.That(draft.config.expectedProjectile.projectileId, Is.EqualTo(918));
            Assert.That(draft.config.effects.Single().expectedActions.Length, Is.EqualTo(9));
        }

        [TestCase("spawn_area_batch")]
        [TestCase("spawn_area_pattern")]
        public void DraftGenerator_ProjectsAreaVariantsWithSharedTraceDeclaration(string actionName)
        {
            var plans = CreatePlans(Plan(7301, Action(actionName, "\"aoe_id\":{\"Kind\":\"Const\",\"ConstValue\":911}")));
            var draft = MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(7101, SingleEffectConfigs(), plans);
            Assert.That(ContainsTrace(draft, "AreaSpawn", 911), Is.True);
            Assert.That(draft.relationships.Any(item => item.parentConfigId == 7301 && item.childKind == "AreaSpawn" && item.childConfigId == 911), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DraftAndCoverage_RejectMissingOrOwnerBoundTimelinePlan(bool ownerBound)
        {
            var configs = SingleEffectConfigs();
            var plans = ownerBound ? CreatePlans("{\"TriggerId\":7301,\"Scope\":\"OwnerBound\",\"EventName\":\"unit.die\"}") : CreatePlans();
            Assert.That(Assert.Throws<InvalidOperationException>(() => MobaAcceptanceDraftGenerator.GenerateContractDraftForSkill(7101, configs, plans)).Message,
                Does.Contain("7301"));
            Assert.That(Assert.Throws<InvalidOperationException>(() => MobaAcceptanceDraftGenerator.FindTimelineEffectSkillIds(configs, plans)).Message,
                Does.Contain("7301"));
        }

        [Test]
        public void DraftGenerator_ShouldExportContractDraftFile()
        {
            var (configs, plans) = LoadPublishedContent();
            var outputDirectory = Path.Combine(ArtifactDirectory, "draft-generator-tests");
            var outputPath = MobaAcceptanceDraftGenerator.ExportContractDraftForSkill(
                10020101,
                configs, plans,
                outputDirectory);
            var loaded = LoadExpectation(outputPath);

            Assert.IsTrue(File.Exists(outputPath), "Draft export file missing: " + outputPath);
            Assert.AreEqual("skill_10020101_contract_draft", loaded.caseId);
            Assert.AreEqual(10020101, loaded.config.skillId);
            Assert.AreEqual("draft", loaded.category);
            Assert.AreEqual(MobaAcceptanceDraftGenerator.GeneratedFrom, loaded.generatedFrom);
            CollectionAssert.Contains(loaded.config.effectIds, 10020101);
        }

        private static MobaConfigDatabase SingleEffectConfigs() => CreateConfigs(
            "[{\"Id\":7101,\"CastFlowId\":7201}]",
            "[{\"Id\":7201,\"Phases\":[{\"Type\":2,\"Timeline\":{\"Events\":[{\"EffectId\":7301}]}}]}]");

        private static MobaConfigDatabase CreateConfigs(string skills, string flows)
        {
            var configs = new MobaConfigDatabase();
            var result = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = JsonConvert.DeserializeObject<SkillDTO[]>(skills),
                [typeof(SkillFlowDTO)] = JsonConvert.DeserializeObject<SkillFlowDTO[]>(flows)
            }, strict: false);
            Assert.That(result.Succeeded, Is.True, result.Error);
            return configs;
        }

        private static TriggerPlanJsonDatabase CreatePlans(params string[] records)
        {
            var plans = new TriggerPlanJsonDatabase();
            plans.LoadFromJson("{\"FormatVersion\":1,\"Triggers\":[" + string.Join(",", records) + "]}");
            return plans;
        }

        private static string Plan(int id, params string[] actions) =>
            "{\"TriggerId\":" + id + ",\"Actions\":[" + string.Join(",", actions) + "]}";

        private static string Action(string name, string args = "") =>
            "{\"ActionId\":" + TriggeringConstants.GetActionId(name).Value + ",\"Args\":{" + args + "}}";

        private static bool ContainsTrace(MobaAcceptanceExpectation draft, string kind, int configId)
        {
            for (var i = 0; i < draft.mustContain.Length; i++)
            {
                if (draft.mustContain[i].kind == kind && draft.mustContain[i].configId == configId) return true;
            }

            return false;
        }
    }
}

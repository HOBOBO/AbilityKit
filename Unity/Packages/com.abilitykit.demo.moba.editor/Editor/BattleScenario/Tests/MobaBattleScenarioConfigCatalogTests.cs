using System.Linq;
using System.Collections.Generic;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.EnvironmentModel;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class MobaBattleScenarioConfigCatalogTests
    {
        [TestCase(340f, false, false, 3)]
        [TestCase(440f, false, false, 3)]
        [TestCase(670f, false, false, 5)]
        [TestCase(840f, false, true, 5)]
        [TestCase(1030f, true, true, 5)]
        [TestCase(1440f, true, true, 5)]
        public void Workspace_LayoutKeepsTabsVisibleAndReservesDetailWidth(float windowWidth, bool sideLibrary, bool sideSteps, int tabsPerRow)
        {
            Assert.That(BattleScenarioEditorLayout.UseSideLibrary(windowWidth), Is.EqualTo(sideLibrary));
            var budget = sideLibrary ? windowWidth - BattleScenarioEditorLayout.LibraryWidth - 16f : windowWidth - 12f;
            var listWidth = BattleScenarioEditorLayout.SideListWidth(budget, .30f, 350f);
            Assert.That(listWidth > 0f, Is.EqualTo(sideSteps));
            Assert.That(BattleScenarioEditorLayout.TabsPerRow(budget, 5), Is.EqualTo(tabsPerRow));
            if (sideSteps)
            {
                var detail = budget - listWidth - BattleScenarioEditorLayout.PaneGap;
                Assert.That(detail, Is.GreaterThanOrEqualTo(BattleScenarioEditorLayout.MinimumDetailWidth));
                Assert.That(BattleScenarioEditorLayout.StackPicker(detail - 28f), Is.False);
            }
        }

        [TestCase(312f, true)]
        [TestCase(449f, true)]
        [TestCase(510f, false)]
        public void Workspace_ConfigPickersFollowDetailWidth(float fieldWidth, bool stacked)
        {
            Assert.That(BattleScenarioEditorLayout.StackPicker(fieldWidth), Is.EqualTo(stacked));
        }

        [Test]
        public void Workspace_FocusOrdersEachExpandedInputByTimeAndPreservesItsSource()
        {
            var first = new TimelineStepBlock { AtMs = 100, Action = "cast_skill", ActorAlias = "caster" };
            var second = new TimelineStepBlock { AtMs = 50, Action = "move_to", ActorAlias = "support" };
            var third = new WaitBlock { AtMs = 100, DurationMs = 300 };
            var composite = new BattleCompositeBlock { Children = new BattleBlock[] { first, second, third } };
            var sources = new List<BattleBlock> { composite };
            var rows = BattleScenarioWindow.ProjectFocusRows(new[] { new BattleScenarioWindow.WorkspaceStep(sources, composite) },
                BattleScenarioWindow.WorkspacePage.Input);

            Assert.That(rows.Select(row => row.Output), Is.EqualTo(new BattleBlock[] { second, first, third }));
            Assert.That(rows.Select(row => row.Ordinal), Is.EqualTo(new[] { 1, 0, 2 }));
            Assert.That(rows.Select(row => row.OrderAtTime), Is.EqualTo(new[] { 1, 1, 2 }));
            Assert.That(rows.All(row => ReferenceEquals(row.Source, composite)), Is.True);
            Assert.That(rows[0].Matches("SUPPORT"), Is.True);
            Assert.That(composite.Children, Is.EqualTo(new BattleBlock[] { first, second, third }));
        }

        [Test]
        public void Workspace_FocusDistinguishesSceneEnvironmentFromExpandedAssertion()
        {
            var actor = new SpawnActorBlock { Alias = "target", TeamId = 2 };
            var expected = new AssertTraceBlock { Kind = "DamageApply", MinCount = 2, MaxCount = 4 };
            var composite = new BattleCompositeBlock { Children = new BattleBlock[] { expected } };
            var scene = new List<BattleBlock> { actor };
            var authoring = new List<BattleBlock> { composite };
            var steps = new[] { new BattleScenarioWindow.WorkspaceStep(scene, actor), new BattleScenarioWindow.WorkspaceStep(authoring, composite) };

            var environment = BattleScenarioWindow.ProjectFocusRows(steps, BattleScenarioWindow.WorkspacePage.Environment, scene).Single();
            var assertion = BattleScenarioWindow.ProjectFocusRows(steps, BattleScenarioWindow.WorkspacePage.Assertions, scene).Single();
            Assert.That(environment.FromScene, Is.True);
            Assert.That(environment.Source, Is.SameAs(actor));
            Assert.That(assertion.FromScene, Is.False);
            Assert.That(assertion.Source, Is.SameAs(composite));
            Assert.That(assertion.Output, Is.SameAs(expected));
            Assert.That(assertion.Caption, Does.Contain("2–4"));
        }

        [Test]
        public void Workspace_SearchMatchesRelevantExpandedOutputsAndPreservesInputOrder()
        {
            var first = new WaitBlock { AtMs = 500, DisplayName = "后续命令", Description = "PowerWindow" };
            var early = new WaitBlock { AtMs = 100, DisplayName = "较早命令" };
            var nested = new WaitBlock { AtMs = 500, DisplayName = "隐藏在预览中的输入", DurationMs = 812 };
            var target = new SpawnActorBlock { Alias = "OnlyInSetup" };
            var composite = new BattleCompositeBlock
            {
                DisplayName = "组合验证",
                Children = new BattleBlock[] { target, new WaitBlock { AtMs = 500 }, nested }
            };
            var source = new List<BattleBlock> { first, early, composite };
            var steps = source.Select(block => new BattleScenarioWindow.WorkspaceStep(source, block)).ToArray();
            var input = BattleScenarioWindow.WorkspacePage.Input;
            var rows = BattleScenarioWindow.ProjectWorkspaceSteps(steps, input);

            Assert.That(rows.Select(step => step.Block), Is.EqualTo(new BattleBlock[] { early, first, composite }));
            Assert.That(source, Is.EqualTo(new BattleBlock[] { first, early, composite }));
            Assert.That(BattleScenarioWindow.MatchesWorkspaceStep(rows[1], input, " powerwindow "), Is.True);
            Assert.That(BattleScenarioWindow.MatchesWorkspaceStep(rows[2], input, nested.DisplayName), Is.True);
            Assert.That(BattleScenarioWindow.MatchesWorkspaceStep(rows[2], input, "812 ms"), Is.True);
            Assert.That(BattleScenarioWindow.MatchesWorkspaceStep(rows[2], input, "OnlyInSetup"), Is.False);
            Assert.That(BattleScenarioWindow.MatchesWorkspaceStep(rows[2], BattleScenarioWindow.WorkspacePage.Environment, "onlyinsetup"), Is.True);
        }

        [SetUp]
        public void RefreshCatalog()
        {
            MobaBattleScenarioConfigCatalog.Refresh();
        }

        [Test]
        public void Workspace_ProjectsCombinedStepAcrossStagesWithoutChangingOriginal()
        {
            var recipe = new MobaCompleteSkillTestBlock { AtMs = 265, Slot = 1 };
            var draft = new List<BattleBlock> { recipe };
            var step = new BattleScenarioWindow.WorkspaceStep(draft, recipe);
            Assert.That(step.Source, Is.SameAs(draft));
            Assert.That(step.Block, Is.SameAs(recipe));
            Assert.That(step.Has(BattleBlockSection.Setup), Is.True);
            Assert.That(step.Has(BattleBlockSection.Timeline), Is.True);
            Assert.That(step.Has(BattleBlockSection.Assertion), Is.True);
            Assert.That(step.InputTime, Is.EqualTo(265));
            Assert.That(draft, Has.Count.EqualTo(1));
        }

        [Test]
        public void Workspace_StandaloneAssertionRoundTripsInAuthoredCase()
        {
            var assertion = new AssertTraceBlock { DisplayName = "伤害至少出现两次", Kind = "DamageApply", MinCount = 2 };
            var added = BattleScenarioWindow.CloneWorkspaceTemplate(assertion, authoring: true);
            var document = new BattleScenarioDocument { CaseId = "workspace-check" };
            document.Authoring.Add(added);

            var restored = BattleScenarioCodec.Parse(BattleScenarioCodec.Serialize(document));
            var actual = BattleScenarioAuthoringExpander.Expand(restored.Authoring).Assertions.Single() as AssertTraceBlock;
            Assert.That(actual, Is.Not.SameAs(assertion));
            Assert.That(actual.Kind, Is.EqualTo("DamageApply"));
            Assert.That(actual.MinCount, Is.EqualTo(2));
            Assert.That(new MobaAssertionFieldRenderer().TryDescribe(actual, out var caption), Is.True);
            Assert.That(caption, Does.Contain("至少 2 次"));
        }

        [Test]
        public void Workspace_StandaloneHostInAuthoringExpandsToSelectableEnvironmentActor()
        {
            var template = new SpawnActorBlock { Alias = "support", HeroId = 101, AttributeTemplateId = 252 };
            var authoring = new List<BattleBlock> { BattleScenarioWindow.CloneWorkspaceTemplate(template, authoring: true) };
            var step = new BattleScenarioWindow.WorkspaceStep(authoring, authoring[0]);
            var scene = new BattleBlock[] { new SpawnActorBlock { Alias = "caster" } };
            var context = new BattleBlockFieldContext(authoring, scene, BattleBlockSection.Timeline,
                step.Outputs(BattleBlockSection.Setup));

            Assert.That(context.Setup.OfType<SpawnActorBlock>().Single().Alias, Is.EqualTo("caster"));
            var actor = context.ExpandedSetup.OfType<SpawnActorBlock>().Single();
            Assert.That(actor.Alias, Is.EqualTo("support"));
            Assert.That(actor.HeroId, Is.EqualTo(101));
            Assert.That(actor.AttributeTemplateId, Is.EqualTo(252));
            Assert.That(actor, Is.Not.SameAs(template));
        }

        [Test]
        public void Workspace_DeveloperToggleDoesNotChangeExistingDraftRepresentation()
        {
            Assert.That(BattleScenarioWindow.UsesAuthoring(0, 2, false), Is.False);
            Assert.That(BattleScenarioWindow.UsesAuthoring(1, 0, true), Is.True);
            Assert.That(BattleScenarioWindow.UsesAuthoring(0, 0, false), Is.True);
        }

        [Test]
        public void Catalog_LoadsHeroSkillAndEffectSources()
        {
            var hero = MobaBattleScenarioConfigCatalog.FindHero(1002);
            Assert.That(hero, Is.Not.Null);
            Assert.That(hero.AttributeTemplateId, Is.EqualTo(1002));

            var skills = MobaBattleScenarioConfigCatalog.SkillChoices(1002, 1002);
            Assert.That(skills.Any(entry => entry.Id == 10020101 && entry.Slot == 1), Is.True);
            Assert.That(MobaBattleScenarioConfigCatalog.FindEffect(10020101), Is.Not.Null);
        }

        [Test]
        public void Catalog_LoadsTriggerReferenceDomains()
        {
            Assert.That(MobaBattleScenarioConfigCatalog.FindBuff(1), Is.Not.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindProjectileLauncher(1), Is.Not.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindProjectile(1), Is.Not.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindAoe(1), Is.Not.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindSummon(1), Is.Not.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindSearchQuery(1), Is.Not.Null);

            Assert.That(MobaBattleScenarioConfigCatalog.ProjectileLaunchers, Is.Not.Empty);
            Assert.That(MobaBattleScenarioConfigCatalog.Projectiles, Is.Not.Empty);
            Assert.That(MobaBattleScenarioConfigCatalog.Aoes, Is.Not.Empty);
            Assert.That(MobaBattleScenarioConfigCatalog.Summons, Is.Not.Empty);
            Assert.That(MobaBattleScenarioConfigCatalog.SearchQueries, Is.Not.Empty);
        }

        [Test]
        public void ModifierParameterChoices_FollowPublishedWritableCatalog()
        {
            var parameters = MobaBattleScenarioConfigCatalog.TriggerWritableModifierParameters;
            Assert.That(parameters.Select(entry => entry.Id), Does.Contain(11));
            Assert.That(parameters.Select(entry => entry.Id), Does.Contain(12));
            Assert.That(parameters.Select(entry => entry.Id), Does.Contain(13));
            Assert.That(parameters.Select(entry => entry.Id), Does.Contain(14));
            Assert.That(parameters.Any(entry => entry.Id == 1), Is.False);
            Assert.That(parameters.Any(entry => entry.Id == 2), Is.False);
            Assert.That(parameters.Single(entry => entry.Id == 12).Name,
                Is.EqualTo("Projectile.Speed"));
        }

        [Test]
        public void GameplayTagChoices_OnlyContainActiveCombatFacts()
        {
            var tags = MobaBattleScenarioConfigCatalog.ActiveGameplayTags;
            Assert.That(tags.Select(entry => entry.Id), Does.Contain(1020));
            Assert.That(tags.Any(entry => entry.Id == 90), Is.False);
            Assert.That(tags.Any(entry => entry.Id == 1100), Is.False);
            Assert.That(tags.All(entry => entry.Kind == MobaBattleScenarioConfigKind.GameplayTag), Is.True);
        }

        [Test]
        public void TraceKind_SelectsTheMatchingConfigDomain()
        {
            var damage = MobaBattleScenarioConfigCatalog.TraceConfigChoices("DamageApply");
            Assert.That(damage, Is.SameAs(MobaBattleScenarioConfigCatalog.Effects));

            var cast = MobaBattleScenarioConfigCatalog.TraceConfigChoices("SkillCast");
            Assert.That(cast, Is.SameAs(MobaBattleScenarioConfigCatalog.Skills));

            var buff = MobaBattleScenarioConfigCatalog.TraceConfigChoices("BuffAdd");
            Assert.That(buff, Is.SameAs(MobaBattleScenarioConfigCatalog.Buffs));
        }

        [Test]
        public void SkillFlow_CascadesReachableEffectsThroughCompositePhases()
        {
            var effects = MobaBattleScenarioConfigCatalog.SkillEffects(10010301);
            Assert.That(effects.Select(entry => entry.Id), Does.Contain(10010301));
            Assert.That(effects.Select(entry => entry.Id), Does.Contain(10010311));
            Assert.That(effects.Select(entry => entry.Id), Does.Contain(10010321));
            Assert.That(MobaBattleScenarioConfigCatalog.SkillFlowIds(10010301), Does.Contain(10010301));
        }

        [Test]
        public void SkillAwareTraceChoices_FilterAndValidateConfigIds()
        {
            var damageChoices = MobaBattleScenarioConfigCatalog.TraceConfigChoices("DamageApply", 10020101);
            Assert.That(damageChoices.Select(entry => entry.Id), Is.EquivalentTo(new[] { 10020101 }));
            Assert.That(MobaBattleScenarioConfigCatalog.PreferredTraceConfigId("DamageApply", 10020101),
                Is.EqualTo(10020101));
            Assert.That(MobaBattleScenarioConfigCatalog.IsTraceConfigCompatible(
                "DamageApply", 10020101, 10020101), Is.True);
            Assert.That(MobaBattleScenarioConfigCatalog.IsTraceConfigCompatible(
                "DamageApply", 10020101, 10010301), Is.False);

            var castChoices = MobaBattleScenarioConfigCatalog.TraceConfigChoices("SkillCast", 10020101);
            Assert.That(castChoices.Select(entry => entry.Id), Is.EqualTo(new[] { 10020101 }));
        }

        [Test]
        public void UnknownIds_RemainAbsentInsteadOfBeingCoerced()
        {
            Assert.That(MobaBattleScenarioConfigCatalog.FindHero(987654321), Is.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindEffect(987654321), Is.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindProjectile(987654321), Is.Null);
            Assert.That(MobaBattleScenarioConfigCatalog.FindSearchQuery(987654321), Is.Null);
        }
    }
}

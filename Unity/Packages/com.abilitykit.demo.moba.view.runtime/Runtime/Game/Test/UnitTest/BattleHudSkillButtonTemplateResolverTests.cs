using AbilityKit.Game.Battle.View.Lib.Skill;
using AbilityKit.Game.Flow;
using AbilityKit.Demo.Moba.Share;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class BattleHudSkillButtonTemplateResolverTests
    {
        [Test]
        public void ConfiguredLoadout_ResolvesTemplateDrivenSlotsAndAppendedBasicAttack()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var loadout = new BattlePlayerLoadout(
                playerId: "mozi_player",
                teamId: 1,
                heroId: 1004,
                attributeTemplateId: 1004,
                level: 1,
                basicAttackSkillId: 10040011,
                skillIds: new[] { 10040101, 10040201, 10040301 },
                spawnIndex: 0);

            Assert.AreEqual(4, resolver.ResolveSkillButtonCount(loadout));

            AssertResolvedSlot(
                resolver,
                loadout,
                slot: 1,
                expectedSkillId: 10040101,
                expectedPreviewShape: BattleHudSkillPreviewShape.DirectionLine,
                expectedIndicatorShape: SkillAimIndicatorShape.DirectionLine);
            AssertResolvedSlot(
                resolver,
                loadout,
                slot: 2,
                expectedSkillId: 10040201,
                expectedPreviewShape: BattleHudSkillPreviewShape.DirectionLine,
                expectedIndicatorShape: SkillAimIndicatorShape.DirectionLine);
            AssertResolvedSlot(
                resolver,
                loadout,
                slot: 3,
                expectedSkillId: 10040301,
                expectedPreviewShape: BattleHudSkillPreviewShape.None,
                expectedIndicatorShape: SkillAimIndicatorShape.Hidden);

            AssertResolvedSlot(
                resolver,
                loadout,
                slot: 4,
                expectedSkillId: 10040011,
                expectedPreviewShape: BattleHudSkillPreviewShape.None,
                expectedIndicatorShape: SkillAimIndicatorShape.Hidden);

            Assert.IsFalse(resolver.TryResolveSkill(loadout, 5, out _, out _, out _));
        }

        [Test]
        public void DajiSkill1_ResolvesDirectionalAreaWithoutChangingDirectionLineSkills()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var daji = CreateLoadout("daji", 1005, 10050001, 10050101, 10050201, 10050301);
            var mozi = CreateLoadout("mozi", 1004, 10040011, 10040101, 10040201, 10040301);

            Assert.IsTrue(resolver.TryResolveSkill(daji, 1, out _, out var template, out var dajiSpec));
            Assert.AreEqual(4, template.Id);
            Assert.AreEqual(BattleHudSkillPreviewShape.DirectionArea, dajiSpec.PreviewShape);
            Assert.AreEqual(SkillAimIndicatorShape.DirectionArea, dajiSpec.IndicatorShape);
            Assert.AreEqual(12f, dajiSpec.Range, 0.0001f);
            Assert.AreEqual(2f, dajiSpec.Width, 0.0001f);
            Assert.AreEqual(264f, dajiSpec.UiLengthPixels, 0.0001f);
            Assert.AreEqual(48f, dajiSpec.UiWidthPixels, 0.0001f);

            Assert.IsTrue(resolver.TryResolveSkill(mozi, 2, out _, out _, out var moziSpec));
            Assert.AreEqual(BattleHudSkillPreviewShape.DirectionLine, moziSpec.PreviewShape);
            Assert.AreEqual(SkillAimIndicatorShape.DirectionLine, moziSpec.IndicatorShape);
        }

        [Test]
        public void ZhaoYunSkills_ResolveDedicatedMechanicMatchedIndicators()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var zhaoYun = CreateLoadout("zhaoyun", 1003, 10030001, 10030101, 10030201, 10030301);

            Assert.IsTrue(resolver.TryResolveSkill(zhaoYun, 1, out _, out var skill1Template, out var skill1Spec));
            Assert.AreEqual(8, skill1Template.Id);
            Assert.AreEqual(BattleHudSkillPreviewShape.None, skill1Spec.PreviewShape);
            Assert.AreEqual(SkillAimIndicatorShape.Hidden, skill1Spec.IndicatorShape);
            Assert.IsFalse(skill1Spec.EnableAim);

            Assert.IsTrue(resolver.TryResolveSkill(zhaoYun, 2, out _, out var skill2Template, out var skill2Spec));
            Assert.AreEqual(9, skill2Template.Id);
            Assert.AreEqual(BattleHudSkillPreviewShape.DirectionArea, skill2Spec.PreviewShape);
            Assert.AreEqual(SkillAimIndicatorShape.DirectionArea, skill2Spec.IndicatorShape);
            Assert.AreEqual(6f, skill2Spec.Range, 0.0001f);
            Assert.AreEqual(3.5f, skill2Spec.Width, 0.0001f);
            Assert.IsTrue(skill2Spec.EnableAim);
            Assert.AreEqual(SkillAimMode.Direction, skill2Spec.AimMode);

            Assert.IsTrue(resolver.TryResolveSkill(zhaoYun, 3, out _, out var skill3Template, out var skill3Spec));
            Assert.AreEqual(10, skill3Template.Id);
            Assert.AreEqual(4.5f, skill3Template.IndicatorWorldWidth, 0.0001f);
            Assert.AreEqual(BattleHudSkillPreviewShape.TargetCircle, skill3Spec.PreviewShape);
            Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, skill3Spec.IndicatorShape);
            Assert.AreEqual(12f, skill3Spec.Range, 0.0001f);
            Assert.AreEqual(4.5f, skill3Spec.Radius, 0.0001f);
            Assert.IsTrue(skill3Spec.UsesTargetPoint);
        }

        [Test]
        public void TargetPointHeroes_ResolveSharedAimSemanticsFromTemplate()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var lianPo = CreateLoadout("lian_po", 1001, 10010011, 10010101, 10010201, 10010301);
            var xiaoQiao = CreateLoadout("xiao_qiao", 1002, 10020011, 10020101, 10020201, 10020301);

            AssertTargetPointSlot(resolver, lianPo, slot: 3, expectedSkillId: 10010301);
            AssertTargetPointSlot(resolver, xiaoQiao, slot: 2, expectedSkillId: 10020201);
        }

        [Test]
        public void SummonerSlots_BindOnlyEquippedButtonsWithExpectedAim()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var loadout = CreateLoadout("jhin", 3001, 30010601, 30010101, 30010201, 30010301, 30010401);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 7 }, resolver.ResolveSlots(loadout));
            Assert.IsTrue(resolver.TryResolveSkill(loadout, 6, out var flash, out _, out var flashSpec));
            Assert.AreEqual(6001, flash.Id);
            Assert.IsTrue(flashSpec.EnableAim);
            Assert.IsTrue(resolver.TryResolveSkill(loadout, 7, out var recover, out _, out var recoverSpec));
            Assert.AreEqual(6002, recover.Id);
            Assert.IsFalse(recoverSpec.EnableAim);
            Assert.IsFalse(resolver.TryResolveSkill(loadout, 8, out _, out _, out _));
        }

        [Test]
        public void JhinLoadout_BindsFourSkillSlotsAndBasicAttackWithPresentationMetadata()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var jhin = CreateLoadout("jhin", 3001, 30010601,
                30010101, 30010201, 30010301, 30010401);

            Assert.AreEqual(7, resolver.ResolveSkillButtonCount(jhin));

            var expected = new[]
            {
                (slot: 1, id: 30010101, template: 24, icon: 901, shape: SkillAimIndicatorShape.SelfCircle),
                (slot: 2, id: 30010201, template: 25, icon: 902, shape: SkillAimIndicatorShape.DirectionLine),
                (slot: 3, id: 30010301, template: 26, icon: 903, shape: SkillAimIndicatorShape.TargetCircle),
                (slot: 4, id: 30010401, template: 27, icon: 904, shape: SkillAimIndicatorShape.Sector),
                (slot: 5, id: 30010601, template: 1, icon: 0, shape: SkillAimIndicatorShape.Hidden),
            };

            foreach (var item in expected)
            {
                Assert.IsTrue(resolver.TryResolveSkill(jhin, item.slot, out var skill, out var template, out var spec));
                Assert.AreEqual(item.id, skill.Id);
                Assert.AreEqual(item.template, template.Id);
                Assert.AreEqual(item.icon, spec.IconId);
                Assert.AreEqual(item.shape, spec.IndicatorShape);
                Assert.IsFalse(string.IsNullOrWhiteSpace(spec.Name));
            }
        }

        [Test]
        public void AnnieLoadout_ResolvesFourConfiguredSkillsAndBasicAttack()
        {
            var resolver = new BattleHudSkillButtonTemplateResolver();
            var annie = CreateLoadout("annie", 3003, 30030101,
                30030201, 30030301, 30030401, 30030501);

            Assert.AreEqual(7, resolver.ResolveSkillButtonCount(annie));

            var expected = new[]
            {
                (slot: 1, id: 30030201, template: 28, shape: SkillAimIndicatorShape.SelfCircle),
                (slot: 2, id: 30030301, template: 30, shape: SkillAimIndicatorShape.FanArea),
                (slot: 3, id: 30030401, template: 1, shape: SkillAimIndicatorShape.Hidden),
                (slot: 4, id: 30030501, template: 29, shape: SkillAimIndicatorShape.TargetCircle),
                (slot: 5, id: 30030101, template: 1, shape: SkillAimIndicatorShape.Hidden),
            };

            foreach (var item in expected)
            {
                Assert.IsTrue(resolver.TryResolveSkill(annie, item.slot, out var skill, out var template, out var spec),
                    "Annie HUD slot failed to resolve: " + item.slot);
                Assert.AreEqual(item.id, skill.Id);
                Assert.AreEqual(item.template, template.Id);
                Assert.AreEqual(item.shape, spec.IndicatorShape);
            }

            Assert.IsTrue(resolver.TryResolveSkill(annie, 1, out _, out var qTemplate, out var qSpec));
            Assert.IsTrue(qTemplate.EnableAim);
            Assert.AreEqual((int)SkillUsePointMode.None, qTemplate.UsePointMode,
                "Annie Q locks a single target and should expose acquisition range without a ground-point aim.");
            Assert.AreEqual(6f, qTemplate.SelfRadius, 0.001f,
                "Annie Q's caster-centered acquisition indicator must match its six-unit target query.");
            Assert.AreEqual(SkillAimIndicatorShape.SelfCircle, qSpec.IndicatorShape);

            Assert.IsTrue(resolver.TryResolveSkill(annie, 2, out _, out var wTemplate, out var wSpec));
            Assert.AreEqual((int)SkillAimMode.Direction, wTemplate.AimMode);
            Assert.AreEqual((int)SkillAimIndicatorShape.FanArea, wTemplate.IndicatorShape);
            Assert.AreEqual(90f, wTemplate.FanAngleDegrees, 0.001f,
                "Annie W's 45-degree half-angle sector must be previewed as a 90-degree fan.");
            Assert.AreEqual(5.5f, wTemplate.FanRadius, 0.001f,
                "Annie W's fan radius must match its authored sector target query.");
            Assert.AreEqual(SkillAimIndicatorShape.FanArea, wSpec.IndicatorShape);

            Assert.IsTrue(resolver.TryResolveSkill(annie, 3, out _, out var eTemplate, out var eSpec));
            Assert.IsFalse(eTemplate.EnableAim,
                "Annie E is a self-cast shield and should release without directional aiming.");
            Assert.AreEqual(SkillAimIndicatorShape.Hidden, eSpec.IndicatorShape);

            Assert.IsTrue(resolver.TryResolveSkill(annie, 4, out _, out var rTemplate, out var rSpec));
            Assert.AreEqual((int)SkillAimMode.Point, rTemplate.AimMode);
            Assert.AreEqual((int)SkillUsePointMode.TargetPoint, rTemplate.UsePointMode);
            Assert.AreEqual(4.5f, rTemplate.IndicatorWorldWidth, 0.001f,
                "Annie R's target circle radius must match its 4.5-unit impact query.");
            Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, rSpec.IndicatorShape);

            Assert.IsFalse(resolver.TryResolveSkill(annie, 6, out _, out _, out _));
        }

        [Test]
        public void BasicAttackRangeRefreshesOnSourceSlotLevelAndWeaponChange()
        {
            var root = new GameObject("BasicAttackRangeHud", typeof(RectTransform), typeof(Canvas));
            var context = BattleContext.Rent();
            var controller = new BattleHudInputController(
                context, root.GetComponent<RectTransform>(), root.GetComponent<Canvas>(), null);
            const int actorId = 1001;
            var loadout = CreateLoadout("jinx", 3002, 30020001, 30020101, 30020102, 30020103, 30020104);
            var response = new BattleEnterGameSnapshot(
                "test", "jinx", actorId, 1, 30, 0, playersLoadout: new[] { loadout });

            try
            {
                controller.Ensure();
                Assert.IsTrue(controller.ApplySkillButtonTemplates(response, "jinx"));
                Apply(1, 30020003, 6.8f);
                Apply(2, 30020003, 7.1f);
                Apply(3, 30020003, 7.4f);
                Apply(4, 30020003, 7.7f);
                Apply(5, 30020003, 8f);
                Apply(5, 30020002, 6f);
            }
            finally
            {
                controller.Dispose();
                BattleContext.Return(context);
                Object.DestroyImmediate(root);
            }

            void Apply(int qLevel, int attackSkillId, float expectedRange)
            {
                Assert.IsTrue(controller.ApplySkillStates(new[]
                {
                    new SkillStateData(actorId, 5, attackSkillId, level: 1),
                    new SkillStateData(actorId, 1, 30020101, level: qLevel),
                }, actorId));
                var spec = controller.SkillSpecs[5];
                Assert.AreEqual(expectedRange, spec.Range, 0.001f);
                Assert.AreEqual(expectedRange, spec.SelfRadius, 0.001f);
                Assert.IsFalse(spec.EnableAim);
            }
        }

        [Test]
        public void SkillStateSnapshot_SwitchesSlotTemplateAndRestoresBaseSkill()
        {
            var root = new GameObject("SkillCandidateHud.Root", typeof(RectTransform), typeof(Canvas));
            var context = BattleContext.Rent();
            var controller = new BattleHudInputController(
                context, root.GetComponent<RectTransform>(), root.GetComponent<Canvas>(), null);
            const int actorId = 1001;
            const int baseSkillId = 10010201;
            const int candidateSkillId = 10020201;
            var loadout = CreateLoadout("lian_po", 1001, 10010011,
                10010101, baseSkillId, 10010301);
            var response = new BattleEnterGameSnapshot(
                "test", "lian_po", actorId, 1, 30, 0, playersLoadout: new[] { loadout });

            try
            {
                controller.Ensure();
                Assert.IsTrue(controller.ApplySkillButtonTemplates(response, "lian_po"));
                Assert.AreEqual(baseSkillId, controller.SkillSpecs[2].SkillId);

                Assert.IsTrue(controller.ApplySkillStates(new[]
                {
                    new SkillStateData(actorId, 2, candidateSkillId, level: 1,
                        cooldownTotalMs: 2000, cooldownRemainingMs: 1000,
                        availability: SkillAvailabilityState.CoolingDown)
                }, actorId));
                Assert.AreEqual(candidateSkillId, controller.SkillSpecs[2].SkillId);
                Assert.AreEqual(controller.SkillSpecs[2].IndicatorShape,
                    controller.InputUi.SkillViews[1].Config.IndicatorShape);
                Assert.IsTrue(controller.SkillStateMatchesTemplate(new SkillStateData(
                    actorId, 2, candidateSkillId, level: 1,
                    availability: SkillAvailabilityState.CoolingDown)));

                Assert.IsTrue(controller.ApplySkillStates(new[]
                {
                    new SkillStateData(actorId, 2, baseSkillId, level: 1,
                        availability: SkillAvailabilityState.Available)
                }, actorId));
                Assert.AreEqual(baseSkillId, controller.SkillSpecs[2].SkillId);
                Assert.AreEqual(controller.SkillSpecs[2].IndicatorShape,
                    controller.InputUi.SkillViews[1].Config.IndicatorShape);
            }
            finally
            {
                controller.Dispose();
                BattleContext.Return(context);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlayerLoadoutResolver_SwitchesBetweenHeroesWithoutUsingResponsePlayer()
        {
            var lianPo = CreateLoadout("lian_po", 1001, 10010011, 10010101, 10010201, 10010301);
            var xiaoQiao = CreateLoadout("xiao_qiao", 1002, 10020011, 10020101, 10020201, 10020301);
            var response = new BattleEnterGameSnapshot(
                "test",
                "lian_po",
                localActorId: 1001,
                randomSeed: 1,
                tickRate: 30,
                inputDelayFrames: 0,
                playersLoadout: new[] { lianPo, xiaoQiao });
            var resolver = new BattleHudSkillButtonTemplateResolver();

            Assert.IsTrue(resolver.TryFindLoadout(response, "xiao_qiao", out var selectedXiaoQiao));
            Assert.AreEqual(1002, selectedXiaoQiao.HeroId);
            AssertTargetPointSlot(resolver, selectedXiaoQiao, slot: 2, expectedSkillId: 10020201);

            Assert.IsTrue(resolver.TryFindLoadout(response, "lian_po", out var selectedLianPo));
            Assert.AreEqual(1001, selectedLianPo.HeroId);
            AssertTargetPointSlot(resolver, selectedLianPo, slot: 3, expectedSkillId: 10010301);

            Assert.IsFalse(resolver.TryFindLoadout(response, "missing_player", out _));
        }

        [Test]
        public void DynamicHud_TargetPointHeroesShowIndicatorAndPublishPreviewAim()
        {
            var root = new GameObject("TargetPointHudTests.Root", typeof(RectTransform), typeof(Canvas));
            var rootRect = root.GetComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(1920f, 1080f);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var context = BattleContext.Rent();
            var controller = new BattleHudInputController(context, rootRect, canvas, null);

            var lianPo = CreateLoadout("lian_po", 1001, 10010011, 10010101, 10010201, 10010301);
            var xiaoQiao = CreateLoadout("xiao_qiao", 1002, 10020011, 10020101, 10020201, 10020301);
            var response = new BattleEnterGameSnapshot(
                "test",
                "lian_po",
                localActorId: 1001,
                randomSeed: 1,
                tickRate: 30,
                inputDelayFrames: 0,
                playersLoadout: new[] { lianPo, xiaoQiao });

            try
            {
                controller.Ensure();
                controller.ApplySkillButtonTemplates(response, "lian_po");
                AssertTargetPointButtonPublishesAim(controller, context, actorId: 1001, slot: 3, skillId: 10010301);

                controller.ApplySkillButtonTemplates(response, "missing_player");
                Assert.AreEqual(10010301, controller.SkillSpecs[3].SkillId);
                Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, controller.InputUi.SkillViews[2].Config.IndicatorShape);

                controller.ApplySkillStates(new[]
                {
                    new SkillStateData(
                        actorId: 1001,
                        slot: 2,
                        skillId: 10010201,
                        level: 1,
                        availability: SkillAvailabilityState.Disabled,
                        disableReason: 1)
                }, 1001);

                var lianPoSkill3 = controller.InputUi.SkillViews[2];
                var lianPoSkill3Rect = (RectTransform)lianPoSkill3.transform;
                var lianPoSkill3Pointer = RectTransformUtility.WorldToScreenPoint(null, lianPoSkill3Rect.position) + Vector2.right * 100f;
                lianPoSkill3.OnPointerDown(new PointerEventData(EventSystem.current)
                {
                    pointerId = 3,
                    position = lianPoSkill3Pointer,
                });
                var skill3Indicator = controller.InputUi.Root.transform.Find("Skill3AimIndicator");
                Assert.IsTrue(skill3Indicator.gameObject.activeSelf);

                controller.ApplySkillButtonTemplates(response, "xiao_qiao");

                Assert.IsFalse(controller.InputUi.SkillViews[2].Config.EnableAim);
                Assert.AreEqual(SkillAimIndicatorShape.Hidden, controller.InputUi.SkillViews[2].Config.IndicatorShape);
                Assert.IsFalse(skill3Indicator.gameObject.activeSelf);
                AssertTargetPointButtonPublishesAim(controller, context, actorId: 1002, slot: 2, skillId: 10020201);
            }
            finally
            {
                controller.Dispose();
                BattleContext.Return(context);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void HudSession_IgnoresForeignEnterGameActorForExplicitLocalPlayer()
        {
            var session = new BattleHudSessionModel();
            session.Synchronize("p2", localActorId: 0, loadoutRevision: 0);

            session.ApplyEnterGameSnapshot("p1", localActorId: 1001);

            Assert.That(session.LocalPlayerId, Is.EqualTo("p2"));
            Assert.That(session.LocalActorId, Is.Zero);

            session.ApplyEnterGameSnapshot("p2", localActorId: 1002);

            Assert.That(session.LocalActorId, Is.EqualTo(1002));
        }

        [Test]
        public void ControlPlayerChange_RebindsXiaoQiaoSlotsOnNextHudCheck()
        {
            var root = new GameObject("ControlPlayerChangeHudTests.Root", typeof(RectTransform), typeof(Canvas));
            var rootRect = root.GetComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(1920f, 1080f);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var context = BattleContext.Rent();
            var controller = new BattleHudInputController(context, rootRect, canvas, null);
            var binding = new BattleHudSkillTemplateBindingState();
            var lianPo = CreateLoadout("p1", 1001, 10010011, 10010101, 10010201, 10010301);
            var xiaoQiao = CreateLoadout("p2", 1002, 10020011, 10020101, 10020201, 10020301);
            var response = new BattleEnterGameSnapshot(
                "test",
                "p1",
                localActorId: 1001,
                randomSeed: 1,
                tickRate: 30,
                inputDelayFrames: 0,
                playersLoadout: new[] { lianPo, xiaoQiao });

            try
            {
                controller.Ensure();
                Assert.IsTrue(binding.RequiresBinding("p1", loadoutRevision: 0));
                Assert.IsTrue(controller.ApplySkillButtonTemplates(response, "p1"));
                binding.MarkBound("p1", loadoutRevision: 0);
                Assert.IsFalse(binding.RequiresBinding("p1", loadoutRevision: 0));
                Assert.IsTrue(
                    binding.RequiresBinding("p1", loadoutRevision: 1),
                    "same player must rebind after an authoritative hero loadout change");
                Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, controller.InputUi.SkillViews[2].Config.IndicatorShape);

                context.LocalControlPlayerId = "p2";
                context.LocalActorId = 1002;

                Assert.IsTrue(binding.RequiresBinding(context.ResolveLocalControlPlayerId(), loadoutRevision: 1));
                Assert.IsTrue(controller.ApplySkillButtonTemplates(response, context.ResolveLocalControlPlayerId()));
                binding.MarkBound(context.ResolveLocalControlPlayerId(), loadoutRevision: 1);

                var skill2 = controller.InputUi.SkillViews[1].Config;
                Assert.IsTrue(skill2.EnableAim);
                Assert.AreEqual(SkillAimMode.Point, skill2.AimMode);
                Assert.AreEqual(SkillUsePointMode.TargetPoint, skill2.UsePointMode);
                Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, skill2.IndicatorShape);
                Assert.AreEqual(10020201, controller.SkillSpecs[2].SkillId);

                var skill3 = controller.InputUi.SkillViews[2].Config;
                Assert.IsFalse(skill3.EnableAim);
                Assert.AreEqual(SkillAimIndicatorShape.Hidden, skill3.IndicatorShape);
                Assert.AreEqual(10020301, controller.SkillSpecs[3].SkillId);
                Assert.IsFalse(binding.RequiresBinding("P2", loadoutRevision: 1));
            }
            finally
            {
                controller.Dispose();
                BattleContext.Return(context);
                Object.DestroyImmediate(root);
            }
        }

        private static void AssertTargetPointButtonPublishesAim(
            BattleHudInputController controller,
            BattleContext context,
            int actorId,
            int slot,
            int skillId)
        {
            var view = controller.InputUi.SkillViews[slot - 1];
            controller.ApplySkillStates(new[]
            {
                new SkillStateData(
                    actorId: actorId,
                    slot: slot,
                    skillId: skillId,
                    level: 1,
                    availability: SkillAvailabilityState.Available)
            }, actorId);

            Assert.IsTrue(view.Config.EnableAim);
            Assert.AreEqual(SkillAimMode.Point, view.Config.AimMode);
            Assert.AreEqual(SkillUsePointMode.TargetPoint, view.Config.UsePointMode);
            Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, view.Config.IndicatorShape);

            var buttonRect = (RectTransform)view.transform;
            var pointerPosition = RectTransformUtility.WorldToScreenPoint(null, buttonRect.position) + Vector2.right * 100f;
            view.OnPointerDown(new PointerEventData(EventSystem.current)
            {
                pointerId = slot,
                position = pointerPosition,
            });

            var indicator = controller.InputUi.Root.transform.Find("Skill" + slot + "AimIndicator");
            Assert.IsNotNull(indicator);
            Assert.IsTrue(indicator.gameObject.activeSelf);
            Assert.IsTrue(context.TryReadHudSkillAimPreview(out var previewSlot, out var dx, out var dz, out _));
            Assert.AreEqual(slot, previewSlot);
            Assert.Greater(new Vector2(dx, dz).magnitude, 0f);
            Assert.LessOrEqual(new Vector2(dx, dz).magnitude, controller.SkillSpecs[slot].Range + 0.0001f);

            view.OnPointerUp(new PointerEventData(EventSystem.current)
            {
                pointerId = slot,
                position = pointerPosition,
            });
        }

        private static BattlePlayerLoadout CreateLoadout(
            string playerId,
            int heroId,
            int basicAttackSkillId,
            params int[] skillIds)
        {
            return new BattlePlayerLoadout(
                playerId,
                teamId: 1,
                heroId: heroId,
                attributeTemplateId: heroId,
                level: 1,
                basicAttackSkillId: basicAttackSkillId,
                skillIds: skillIds,
                spawnIndex: 0);
        }

        private static void AssertTargetPointSlot(
            BattleHudSkillButtonTemplateResolver resolver,
            in BattlePlayerLoadout loadout,
            int slot,
            int expectedSkillId)
        {
            Assert.IsTrue(resolver.TryResolveSkill(loadout, slot, out _, out _, out var spec));
            Assert.AreEqual(expectedSkillId, spec.SkillId);
            Assert.AreEqual(BattleHudSkillPreviewShape.TargetCircle, spec.PreviewShape);
            Assert.AreEqual(SkillAimIndicatorShape.TargetCircle, spec.IndicatorShape);
            Assert.IsTrue(spec.EnableAim);
            Assert.AreEqual(SkillAimMode.Point, spec.AimMode);
            Assert.AreEqual(SkillUsePointMode.TargetPoint, spec.UsePointMode);
            Assert.IsTrue(spec.UsesTargetPoint);
            Assert.Greater(spec.Range, 0f);
            Assert.Greater(spec.Radius, 0f);
        }

        private static void AssertResolvedSlot(
            BattleHudSkillButtonTemplateResolver resolver,
            in BattlePlayerLoadout loadout,
            int slot,
            int expectedSkillId,
            BattleHudSkillPreviewShape expectedPreviewShape,
            SkillAimIndicatorShape expectedIndicatorShape)
        {
            Assert.IsTrue(resolver.TryResolveSkill(loadout, slot, out var skill, out _, out var spec), $"slot {slot} should resolve.");
            Assert.IsNotNull(skill, $"slot {slot} should resolve a concrete skill config.");
            Assert.AreEqual(expectedSkillId, skill.Id);
            Assert.AreEqual(expectedSkillId, spec.SkillId);
            Assert.AreEqual(expectedPreviewShape, spec.PreviewShape);
            Assert.AreEqual(expectedIndicatorShape, spec.IndicatorShape);
        }
    }
}

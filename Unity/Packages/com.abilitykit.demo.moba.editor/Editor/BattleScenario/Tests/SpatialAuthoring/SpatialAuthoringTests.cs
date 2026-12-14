#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Scenario;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    /// <summary>
    /// 核对空间编辑写回真实草稿的路径、场景所有权与时间线边界。
    /// </summary>
    public sealed class SpatialAuthoringTests
    {
        [Test]
        public void PlacementAndAimPersistThroughExistingCaseSaveAndCompiler()
        {
            var source = RepresentativeCase();
            WithCase(source, null, (window, path, scene) =>
            {
                var draft = window.BuildSpatialDraft();
                var wall = draft.Items.Single(item => item.Key == "wall");
                Assert.That(draft.Position(wall, new Vector3(15, 1, 3)), Is.True);
                Assert.That(draft.Size(wall, new Vector3(7, 2, 1)), Is.True);
                Assert.That(draft.Position(draft.Actor("runner"), new Vector3(14, 0, -3)), Is.True);
                Assert.That(draft.Aim(draft.Inputs[0], SpatialTool.Point, Vector3.zero), Is.False);
                var cast = draft.Inputs.Single(input => input.Actor == "runner" && input.Action == "cast_skill");
                Assert.That(draft.Aim(cast, SpatialTool.Move, Vector3.zero), Is.False);
                Assert.That(draft.Aim(cast, SpatialTool.Point, new Vector3(14, 0, 7)), Is.True);
                Assert.That(draft.Aim(cast, SpatialTool.Direction, Vector3.right), Is.True);
                Assert.That(draft.Aim(cast, SpatialTool.Target, Vector3.zero, "opponent"), Is.True);
                Assert.That(draft.Time(cast, 1150), Is.True);
                Assert.That(draft.Time(cast, 1150), Is.False);
                window.Undo();
                draft = window.BuildSpatialDraft();
                cast = draft.Inputs.Single(input => input.Actor == "runner" && input.Action == "cast_skill");
                Assert.That(cast.Time, Is.EqualTo(1070));
                Assert.That(cast.Target, Is.EqualTo("opponent"));
                Assert.That(draft.Time(cast, 1130), Is.True);
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                draft = window.BuildSpatialDraft();
                Assert.That(draft.Actor("runner").Position, Is.EqualTo(new Vector3(14, 0, -3)));
                var compiled = BattleScenarioCompiler.Compile(BattleScenarioCodec.Load(path));
                var step = compiled.Timeline.Single(input => input.ActorAlias == "runner" && input.Action == "cast_skill");
                Assert.That(step.AtMs, Is.EqualTo(1130));
                Assert.That(step.Position.Value.Z, Is.EqualTo(7));
                Assert.That(step.Direction.Value.X, Is.EqualTo(1));
                Assert.That(step.TargetAlias, Is.EqualTo("opponent"));
                Assert.That(compiled.Obstacles.Single().Size.X, Is.EqualTo(7));
                Assert.That(compiled.Obstacles.Single().Position.X, Is.EqualTo(15));
                Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)), Is.EqualTo(new[] { path }));
            });
        }

        [Test]
        public void ReferencedEnvironmentStaysReadOnlyWhileInputsRemainEditable()
        {
            var source = RepresentativeCase();
            var shared = new BattleSceneDocument { SceneId = "shared" };
            shared.Sections.Setup.AddRange(source.Sections.Setup);
            source.Sections.Setup.Clear();
            source.ScenarioRef = "shared.battlescene";
            WithCase(source, shared, (window, path, scene) =>
            {
                var bytes = File.ReadAllBytes(scene);
                var draft = window.BuildSpatialDraft();
                var wall = draft.Items.Single(item => item.Key == "wall");
                Assert.That(wall.Editable, Is.False);
                Assert.That(draft.Position(wall, Vector3.zero), Is.False);
                Assert.That(draft.Size(wall, Vector3.one), Is.False);
                Assert.That(draft.AddActor(Vector3.zero), Is.Null);
                Assert.That(draft.AddObstacle(Vector3.zero, "box"), Is.Null);
                Assert.That(draft.Time(draft.Inputs[0], 410), Is.True);
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                Assert.That(File.ReadAllBytes(scene), Is.EqualTo(bytes));
                Assert.That(BattleScenarioCodec.Load(path).Sections.Setup, Is.Empty);
            });
        }

        [Test]
        public void AdditionsAndProjectionRespectSeparateSourceLists()
        {
            var setup = new List<BattleBlock>();
            var timeline = new List<BattleBlock>();
            var undo = 0;
            SpatialDraft Draft() => new SpatialDraft(setup, timeline, new List<BattleBlock>(), Array.Empty<BattleBlock>(),
                Array.Empty<BattleBlock>(), false, () => undo++);
            var actor = (SpawnActorBlock)Draft().AddActor(new Vector3(3, 1, 2), 1004, 1004);
            Assert.That(Draft().AddActor(Vector3.zero), Is.Not.Null);
            Assert.That(setup.OfType<SpawnActorBlock>().Select(block => block.Alias).Distinct().Count(), Is.EqualTo(2));
            Assert.That(Draft().AddObstacle(Vector3.one, "box"), Is.TypeOf<PlaceObstacleBlock>());
            var input = (TimelineStepBlock)Draft().AddInput(actor.Alias, "move_to", 700);
            Assert.That(input.Position.Value.X, Is.EqualTo(3));
            Assert.That(timeline, Is.EqualTo(new[] { input }));
            Assert.That(undo, Is.EqualTo(4));
        }

        [Test]
        public void RetimingChangesOnlyTheSelectedInputAndKeepsExistingOrder()
        {
            var source = RepresentativeCase();
            WithCase(source, null, (window, path, _) =>
            {
                var draft = window.BuildSpatialDraft();
                var cast = draft.Inputs.Single(input => input.Time == 1070);
                Assert.That(draft.Time(cast, 950), Is.True);
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                ((TimelineStepBlock)source.Sections.Timeline[2]).AtMs = 950;
                Assert.That(BattleScenarioCodec.Serialize(BattleScenarioCodec.Load(path)), Is.EqualTo(BattleScenarioCodec.Serialize(source)));

                draft = window.BuildSpatialDraft();
                var moved = draft.Inputs.Single(input => input.Time == 950);
                Assert.That(draft.Time(moved, 600), Is.True);
                Assert.That(window.BuildSpatialDraft().Inputs.Where(input => input.Time == 600).Select(input => input.Actor),
                    Is.EqualTo(new[] { "opponent", "runner" }));
            });
        }

        [Test]
        public void InsertingAndCopyingAtCursorSaveIndependentInputsInOriginalSections()
        {
            WithCase(RepresentativeCase(), null, (window, path, _) =>
            {
                var draft = window.BuildSpatialDraft();
                var cast = draft.Inputs.Single(input => input.Time == 1070);
                Assert.That(draft.Aim(cast, SpatialTool.Target, Vector3.zero, "opponent"), Is.True);
                var inserted = draft.AddInput("opponent", "move_to", 725);
                var copied = draft.DuplicateInput(cast, 950) as TimelineStepBlock;
                Assert.That(copied, Is.Not.Null);
                Assert.That(copied, Is.Not.SameAs(cast.Block));
                Assert.That(copied.ActorAlias, Is.EqualTo(cast.Actor));
                Assert.That(copied.Slot, Is.EqualTo(cast.Slot));
                Assert.That(copied.TargetAlias, Is.EqualTo(cast.Target));
                Assert.That(SpatialDraft.Vector(copied.Position.Value), Is.EqualTo(cast.Point));
                Assert.That(SpatialDraft.Vector(copied.Direction.Value), Is.EqualTo(cast.Direction));
                Assert.That(cast.Time, Is.EqualTo(1070));
                Assert.That(inserted, Is.Not.Null);
                window.Undo();
                draft = window.BuildSpatialDraft();
                Assert.That(draft.Inputs.Any(input => input.Time == 950), Is.False);
                Assert.That(draft.Inputs.Single(input => input.Time == 725).Actor, Is.EqualTo("opponent"));
                Assert.That(draft.DuplicateInput(draft.Inputs.Single(input => input.Time == 1070), 950), Is.Not.Null);
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                var compiled = BattleScenarioCompiler.Compile(BattleScenarioCodec.Load(path));
                Assert.That(compiled.Timeline.Single(input => input.AtMs == 950).TargetAlias, Is.EqualTo("opponent"));
                Assert.That(compiled.Timeline.Single(input => input.AtMs == 725).Action, Is.EqualTo("move_to"));
            });

            var author = new CastSkillBlock { AtMs = 450, CasterAlias = "runner", TargetAlias = "opponent", Slot = 3 };
            var derived = new TimelineStepBlock { AtMs = 500, Action = "cast_skill" };
            var authors = new List<BattleBlock> { author };
            var timeline = new List<BattleBlock>();
            var undo = 0;
            var authorsDraft = new SpatialDraft(new List<BattleBlock>(), timeline, authors, Array.Empty<BattleBlock>(), new[] { derived }, false, () => undo++);
            Assert.That(authorsDraft.DuplicateInput(authorsDraft.Inputs[1], 550), Is.Null);
            Assert.That(authorsDraft.DuplicateInput(new SpatialInput(derived, true), 550), Is.Null);
            Assert.That(authorsDraft.DuplicateInput(authorsDraft.Inputs[0], 550), Is.TypeOf<CastSkillBlock>());
            Assert.That(((CastSkillBlock)authors[1]).AtMs, Is.EqualTo(550));
            Assert.That(((CastSkillBlock)authors[1]).TargetAlias, Is.EqualTo("opponent"));
            Assert.That(author.AtMs, Is.EqualTo(450));
            Assert.That(timeline, Is.Empty);
            Assert.That(undo, Is.EqualTo(1));
        }

        [Test]
        public void ZoomAndDragUseTheVisibleMillisecondsWithoutAdvancingBattle()
        {
            var full = new SpatialTimelineRange(0, 2500);
            var zoom = full.Zoom(2500, 1250, zoomIn: true);
            Assert.That(zoom.Start, Is.EqualTo(625));
            Assert.That(zoom.Ratio(1250), Is.EqualTo(.5));
            Assert.That(zoom.TimeAt(.26), Is.EqualTo(950));
            Assert.That(zoom.DragTime(1070, -.096), Is.EqualTo(950));
            Assert.That(zoom.DragTime(1070, -2), Is.EqualTo(625));
            Assert.That(zoom.Reveal(2250, 2500).End, Is.EqualTo(2500));
            var limit = SpatialTimeline.Duration(int.MaxValue);
            var end = SpatialTimelineRange.At(int.MaxValue, 100, limit);
            Assert.That(end.TimeAt(1), Is.EqualTo(int.MaxValue));
            Assert.That(end.Zoom(limit, int.MaxValue, zoomIn: true).Span, Is.EqualTo(100));
            var timeline = new SpatialTimeline();
            timeline.SetCursor(950);
            timeline.Cancel();
            Assert.That(timeline.Cursor, Is.EqualTo(950));
        }

        [Test]
        public void MoveHandleProjectsPointerAndSnapsOnlyTheChosenAxis()
        {
            var anchor = new Vector2(120, 90);
            var viewport = new Rect(0, 0, 360, 260);
            var handle = new SpatialMoveHandle(anchor, anchor + new Vector2(10, 0), anchor + new Vector2(0, -8));
            Assert.That(handle.Hit(anchor + new Vector2(42, 1), viewport), Is.EqualTo(SpatialMoveAxis.X));
            Assert.That(handle.Hit(anchor + new Vector2(1, -42), viewport), Is.EqualTo(SpatialMoveAxis.Z));
            Assert.That(handle.Hit(anchor, viewport), Is.EqualTo(SpatialMoveAxis.Free));
            Assert.That(handle.Hit(anchor + new Vector2(42, 1), new Rect(0, 0, 160, 260)), Is.EqualTo(SpatialMoveAxis.Free));
            var original = new Vector3(14.1f, 2.1f, -3.8f);
            Assert.That(SpatialMoveHandle.Move(original, SpatialMoveAxis.X, new Vector2(12, -19), handle.Projection(SpatialMoveAxis.X), .5f),
                Is.EqualTo(new Vector3(15.5f, original.y, original.z)));
            Assert.That(SpatialMoveHandle.Move(original, SpatialMoveAxis.Z, new Vector2(20, -16), handle.Projection(SpatialMoveAxis.Z), .5f),
                Is.EqualTo(new Vector3(original.x, original.y, -2f)));
            Assert.That(SpatialMoveHandle.Move(original, SpatialMoveAxis.X, new Vector2(0, 10), handle.Projection(SpatialMoveAxis.X), .5f),
                Is.EqualTo(original));
        }

        [Test]
        public void ActorPlacementAndConfigurationPersistWithoutChangingAliasOrInputs()
        {
            var source = RepresentativeCase();
            WithCase(source, null, (window, path, _) =>
            {
                var draft = window.BuildSpatialDraft();
                var item = draft.Actor("runner");
                var original = item.Position.Value;
                var position = SpatialMoveHandle.Move(original, SpatialMoveAxis.X, new Vector2(16, 10), new Vector2(8, 0), .5f);
                Assert.That(draft.Position(item, position), Is.True);
                Assert.That(draft.SetActorHero(item, 3005), Is.True);
                Assert.That(((SpawnActorBlock)item.Block).AttributeTemplateId, Is.EqualTo(1004));
                Assert.That(draft.ActorCastSlots("RUNNER"), Is.EqualTo(new[] { 1 }));
                Assert.That(draft.SetActorTemplate(item, 3005), Is.True);
                window.Undo();
                draft = window.BuildSpatialDraft();
                item = draft.Actor("runner");
                Assert.That(item.Position, Is.EqualTo(position));
                Assert.That(((SpawnActorBlock)item.Block).HeroId, Is.EqualTo(3005));
                Assert.That(((SpawnActorBlock)item.Block).AttributeTemplateId, Is.EqualTo(1004));
                Assert.That(draft.SetActorTemplate(item, 3005), Is.True);
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                var originalActor = source.Sections.Setup.OfType<SpawnActorBlock>().Single(actor => actor.Alias == "runner");
                originalActor.Position = SpatialDraft.Vector(position);
                originalActor.HeroId = 3005;
                originalActor.AttributeTemplateId = 3005;
                Assert.That(BattleScenarioCodec.Serialize(BattleScenarioCodec.Load(path)), Is.EqualTo(BattleScenarioCodec.Serialize(source)));
            });
        }

        [Test]
        public void MobaInspectorCatalogUsesPublishedHeroTemplateAndSlots()
        {
            var hero = BattleScenarioEditorIntegration.SpatialHeroCatalog().Single(entry => entry.Id == 1004);
            Assert.That(hero.Name, Is.Not.Empty);
            Assert.That(hero.UsesBoundTemplate, Is.True);
            Assert.That(BattleScenarioEditorIntegration.SpatialAttributeCatalog().Any(entry => entry.Id == hero.Attributes), Is.True);
            Assert.That(BattleScenarioEditorIntegration.SpatialHeroSkillSlots(hero.Id).ContainsKey(1), Is.True);
        }

        [Test]
        public void PlanPreviewFollowsCursorAndDraftTimeWithoutMutatingTheScenario()
        {
            WithCase(RepresentativeCase(), null, (window, path, _) =>
            {
                var originalSource = File.ReadAllText(path);
                var draft = window.BuildSpatialDraft();
                var cast = draft.Inputs.Single(input => input.Time == 1070);
                var point = new Vector3(14, 0, 9);
                var aroundCast = SpatialPlanPreview.Build(draft, 950, cast, input => ReferenceEquals(input, cast) ? 950 : input.Time.GetValueOrDefault(),
                    previewPoint: point);
                Assert.That(aroundCast.Select(entry => entry.Time), Is.EqualTo(new[] { 950, 600, 400 }));
                Assert.That(aroundCast[0].Selected, Is.True);
                Assert.That(aroundCast[0].Point, Is.EqualTo(point));
                Assert.That(aroundCast[0].Origin, Is.EqualTo(new Vector3(14, 0, -4)));
                Assert.That(aroundCast[1].Origin, Is.EqualTo(new Vector3(14, 0, -9)));
                Assert.That(cast.Time, Is.EqualTo(1070));
                Assert.That(cast.Point, Is.Not.EqualTo(point));

                var nearStop = SpatialPlanPreview.Build(draft, 2100, cast, input => input.Time.GetValueOrDefault());
                Assert.That(nearStop.Select(entry => entry.Time), Is.EqualTo(new[] { 1070, 2100 }));
                Assert.That(nearStop[1].StopsMove, Is.True);
                Assert.That(nearStop[1].Direction, Is.Null);
                var selectedOnly = SpatialPlanPreview.Build(draft, 2100, cast, input => input.Time.GetValueOrDefault(), nearby: false);
                Assert.That(selectedOnly.Select(entry => entry.Input.Block), Is.EqualTo(new[] { cast.Block }));
                Assert.That(File.ReadAllText(path), Is.EqualTo(originalSource));
            });
        }

        [Test]
        public void PlanPreviewKeepsKnownPointsAndLabelsInvalidOrNonSpatialInputs()
        {
            var missingTarget = new TimelineStepBlock { AtMs = 400, Action = "cast_skill", ActorAlias = "missing-actor", TargetAlias = "missing-target",
                Position = new TestVector3(8, 0, 4) };
            var wait = new WaitBlock { AtMs = 410 };
            var derived = new TimelineStepBlock { AtMs = 420, Action = "move_to", ActorAlias = "missing-actor" };
            var draft = new SpatialDraft(new List<BattleBlock>(), new List<BattleBlock> { missingTarget, wait }, new List<BattleBlock>(),
                Array.Empty<BattleBlock>(), new[] { derived }, false, () => Assert.Fail("读取配置投影不应写入草稿"));
            var entries = SpatialPlanPreview.Build(draft, 400, null, input => input.Time.GetValueOrDefault());
            Assert.That(entries[0].Point, Is.EqualTo(new Vector3(8, 0, 4)));
            Assert.That(entries[0].Origin, Is.Null);
            Assert.That(entries[0].Target, Is.Null);
            Assert.That(entries[0].HasWarning, Is.True);
            Assert.That(entries[0].Note, Does.Contain("missing-target"));
            Assert.That(entries[1].HasWarning, Is.False);
            Assert.That(entries[1].Note, Is.Not.Empty);
            Assert.That(entries[2].HasWarning, Is.True);
            Assert.That(entries[2].Input.Editable, Is.False);
            Assert.That(entries[2].Note, Does.Contain("未配置移动目标点"));
        }

        [Test]
        public void OverlappingPlanBadgesSelectTheirOwnInputAndRevealItsCard()
        {
            var steps = Enumerable.Range(0, 10).Select(index => (BattleBlock)new TimelineStepBlock
                { AtMs = 400, Action = "move_to", Position = new TestVector3(8, 0, 4) }).ToList();
            var draft = new SpatialDraft(new List<BattleBlock>(), steps, new List<BattleBlock>(), Array.Empty<BattleBlock>(), Array.Empty<BattleBlock>(), false,
                () => Assert.Fail("选择预览标记不应写入草稿"));
            var selected = draft.Inputs.Last();
            var entries = SpatialPlanPreview.Build(draft, 400, selected, input => input.Time.GetValueOrDefault());
            Assert.That(entries.Select(entry => entry.Input.Block), Is.EqualTo(new[] { selected.Block }.Concat(steps.Take(6))));
            var markers = SpatialPlanOverlay.Layout(new Rect(0, 0, 400, 180), entries, _ => new Vector2(190, 90), 4f, _ => 100f);
            Assert.That(markers.All(marker => marker.Badge.HasValue), Is.True);
            foreach (var marker in markers)
                Assert.That(SpatialPlanOverlay.Pick(markers, marker.Badge.Value.center).Block, Is.SameAs(marker.Entry.Input.Block));
            Assert.That(SpatialPlanOverlay.Pick(markers, new Vector2(-10, -10)), Is.Null);
            Assert.That(SpatialPlanOverlay.Pick(markers, new Vector2(190, 90)), Is.Null);
            var timeline = new SpatialTimeline();
            timeline.RevealInput(markers[0].Entry.Input);
            Assert.That(timeline.Cursor, Is.EqualTo(400));
            Assert.That(SpatialTimeline.RevealScroll(0, 100, new Rect(0, 140, 20, 23)), Is.EqualTo(63));
            Assert.That(SpatialTimeline.RevealScroll(80, 100, new Rect(0, 20, 20, 23)), Is.EqualTo(20));
        }

        [TestCase(130f)]
        [TestCase(249f)]
        public void PlanBadgeAvoidsObjectLabelsAndKeepsItsHitTarget(float anchorX)
        {
            var step = new TimelineStepBlock { AtMs = 600, Action = "cast_skill", Position = new TestVector3(7, 0, 1) };
            var draft = new SpatialDraft(new List<BattleBlock>(), new List<BattleBlock> { step }, new List<BattleBlock>(),
                Array.Empty<BattleBlock>(), Array.Empty<BattleBlock>(), false, () => Assert.Fail("布局不应修改草稿"));
            var input = draft.Inputs.Single();
            var entries = SpatialPlanPreview.Build(draft, 600, input, item => item.Time.GetValueOrDefault());
            var viewport = new Rect(20, 30, 240, 130);
            var anchor = new Vector2(anchorX, 94);
            var original = SpatialPlanOverlay.Layout(viewport, entries, _ => anchor, 4f, _ => 100f).Single().Badge.Value;
            var actorLabel = new Rect(original.x + 4, original.y - 5, 44, 18);
            var markers = SpatialPlanOverlay.Layout(viewport, entries, _ => anchor, 4f, _ => 100f, new[] { actorLabel });
            var badge = markers.Single().Badge.Value;
            Assert.That(badge.Overlaps(actorLabel), Is.False);
            Assert.That(viewport.Contains(badge.min) && viewport.Contains(badge.max), Is.True);
            Assert.That(SpatialPlanOverlay.Pick(markers, actorLabel.center), Is.Null);
            Assert.That(SpatialPlanOverlay.Pick(markers, badge.center), Is.SameAs(input));
        }

        [Test]
        public void AcceptanceTemplatePreviewShowsDifferentAimsWithoutTouchingTheCurrentDraft()
        {
            WithCase(RepresentativeCase(), null, (window, path, _) =>
            {
                var initial = window.BuildSpatialDraft();
                var originalText = File.ReadAllText(path);
                var hitTemplate = BattleScenarioEditorIntegration.AcceptanceTemplates.Single(template => template.Title == "拉克丝 Q：命中");
                var missTemplate = BattleScenarioEditorIntegration.AcceptanceTemplates.Single(template => template.Title == "拉克丝 Q：未命中");
                var hit = window.PrepareAcceptancePreview(hitTemplate);
                var miss = window.PrepareAcceptancePreview(missTemplate);
                var hitInput = hit.Spatial.Inputs.Single();
                var missInput = miss.Spatial.Inputs.Single();
                Assert.That(hitInput.Time, Is.EqualTo(600));
                Assert.That(hitInput.Direction, Is.EqualTo(Vector3.forward));
                Assert.That(missInput.Direction, Is.EqualTo(Vector3.right));
                Assert.That(hitInput.Point, Is.Not.EqualTo(missInput.Point));
                Assert.That(hit.Spatial.Actor("target").Position, Is.Not.Null);
                Assert.That(hit.Spatial.Position(hit.Spatial.Actor("target"), Vector3.zero), Is.False);
                Assert.That(hit.Spatial.Time(hitInput, 250), Is.False);
                Assert.That(hit.Spatial.DuplicateInput(hitInput, 250), Is.Null);
                Assert.That(hit.Spatial.AddInput("caster", "cast_skill", 250), Is.Null);
                Assert.That(window.BuildSpatialDraft().Inputs.Select(input => input.Block), Is.EqualTo(initial.Inputs.Select(input => input.Block)));
                Assert.That(File.ReadAllText(path), Is.EqualTo(originalText));
            });
        }

        [Test]
        public void AcceptingPreviewGeneratesTheDisplayedScenarioAndSupportsUndo()
        {
            WithCase(RepresentativeCase(), null, (window, path, _) =>
            {
                var originalText = File.ReadAllText(path);
                var template = BattleScenarioEditorIntegration.AcceptanceTemplates.Single(entry => entry.Title == "拉克丝 Q：未命中");
                var preview = window.PrepareAcceptancePreview(template);
                var sharedScene = File.ReadAllBytes(preview.ScenePath);
                window.CreateDraftFromAcceptancePreview(preview);
                var draftPath = Path.Combine(Path.GetDirectoryName(path), "generated.battlescenario");
                Assert.That(File.Exists(draftPath), Is.False);
                try
                {
                    Assert.That(window.TrySaveCaseToPath(draftPath), Is.True);
                    Assert.That(ScenarioCodec.Serialize(BattleScenarioCompiler.CompileFile(draftPath)), Is.EqualTo(ScenarioCodec.Serialize(preview.Scenario)));
                    Assert.That(File.ReadAllBytes(preview.ScenePath), Is.EqualTo(sharedScene));
                    window.Undo();
                    Assert.That(window.BuildSpatialDraft().Inputs.Select(input => input.Time), Is.EqualTo(new[] { 400, 600, 1070, 2100 }));
                    Assert.That(File.ReadAllText(path), Is.EqualTo(originalText));
                }
                finally { File.Delete(draftPath); }
            });
        }

        [Test]
        public void IsolatedPreviewDoesNotModifyOpenUnityScenesAndIsClosedOnDispose()
        {
            var initial = EditorSceneManager.previewSceneCount;
            var activeScenes = EditorSceneManager.GetSceneManagerSetup().Select(scene => scene.path).ToArray();
            using (var stage = new SpatialPreviewStage())
            {
                Assert.That(EditorSceneManager.IsPreviewScene(stage.Camera.scene), Is.True);
                Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(initial + 1));
                Assert.That(EditorSceneManager.GetSceneManagerSetup().Select(scene => scene.path), Is.EqualTo(activeScenes));
            }
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(initial));
        }

        [Test]
        public void MovementCombinationIsDiscoverableInTheRegularCaseLibrary()
        {
            var matches = BattleScenarioCaseEntry.Filter(BattleScenarioCaseEntry.ReadDirectory(FlowsDirectory()), "持续移动", tag: "movement");
            var entry = matches.Single(item => item.CaseId == "motion-lab-walk-dash-knockback-wall");
            Assert.That(entry.Path, Is.EqualTo(RepresentativeCasePath()));
            Assert.That(entry.Label, Does.Contain("持续移动、突进、击退与墙体"));
        }

        private static string FlowsDirectory() => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows"));

        private static string RepresentativeCasePath() => Path.Combine(FlowsDirectory(), "Movement", "walk-dash-knockback-wall.battlescenario");

        private static BattleScenarioDocument RepresentativeCase() => BattleScenarioCodec.Load(RepresentativeCasePath());

        private static void WithCase(BattleScenarioDocument document, BattleSceneDocument shared, Action<BattleScenarioWindow, string, string> test)
        {
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-spatial-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "test.battlescenario");
            var scene = Path.Combine(directory, "shared.battlescene");
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                if (shared != null) BattleScenarioCodec.SaveScene(scene, shared);
                BattleScenarioCodec.Save(path, document);
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                test(window, path, scene);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(path);
                File.Delete(scene);
                Directory.Delete(directory);
            }
        }
    }
}
#endif

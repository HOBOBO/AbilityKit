using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Game.Battle.Component;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using ActionEditorApp = NBC.ActionEditor.App;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class MobaSkillFlowCompositePreviewTests
    {
        [Test]
        public void CastBindingInspection_UsesFlowReferencesAndReportsConfiguredAndUnconfiguredSkills()
        {
            const int boundSkill = 30050401;
            var flowAsset = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
            var flow = flowAsset.dataList.Single(item => item.Id == boundSkill);
            var stage = MobaSkillFlowStructure.Read(flow, 0).SelectMany(item => item.Flatten())
                .Select(item => item.Phase).OfType<SkillTimelinePhaseDef>().Single();
            var source = MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(stage.MobaLogicTimeline));
            Assert.That(source, Is.Not.Null);
            var shared = new SkillFlowDef { Id = 94001, Phases = new() { stage } };
            Assert.That(MobaTimelineCastBindings.ReferencingFlows(source, new[] { flow, shared }),
                Is.EquivalentTo(new[] { flow.Id, shared.Id }));

            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var unconfiguredSkill = content.Rows(MobaExplainPublishedContent.Skills).Single(item => item.Value<int>("Id") == 30030101);
            var rows = MobaTimelineCastBindings.Read(new[] { flow.Id, unconfiguredSkill.Value<int>("CastFlowId") }, content);
            var bound = rows.Single(item => item.SkillId == boundSkill && item.HeroId == 3005);
            Assert.That(bound.Issue, Is.Null);
            Assert.That(bound.State, Is.EqualTo("life/alive/action/casting"));
            var animation = bound.Animations.Single();
            Assert.That(animation.AnimatorState, Is.EqualTo("Base Layer.Gragas_Model_SpellE"));
            Assert.That(animation.HasCatalogLink, Is.True);
            Assert.That(animation.ModelId, Is.EqualTo(3005));
            Assert.That(animation.ActionKey, Is.EqualTo("Base Layer.Gragas_Model_SpellE"));
            Assert.That(animation.FrameCount, Is.Positive);
            Assert.That(animation.FrameRate, Is.Positive);
            var missing = rows.Single(item => item.SkillId == unconfiguredSkill.Value<int>("Id") && item.HeroId == 3003);
            Assert.That(missing.Issue, Is.Not.Empty);
            Assert.That(missing.Animations, Is.Empty);
        }

        [Test]
        public void CastBindingInspection_DistinguishesStableKeysEvenWhenTheyShareAnimatorState()
        {
            CharacterPresentationAction Play(string key) => new CharacterPresentationAction
            {
                Type = "play", AnimatorState = "Base Layer.Cast", ModelId = key == null ? 0 : 10, AnimationKey = key
            };
            var action = new CharacterPresentationAction
            {
                Type = "sequence", Actions = new List<CharacterPresentationAction>
                {
                    Play("skill.one"), Play("skill.two"), Play("skill.one"), Play(null),
                    new CharacterPresentationAction { Type = "wait" },
                },
            };

            var rows = MobaTimelineCastBindings.ReadPlaybacks(action);
            Assert.That(rows.Where(row => row.HasCatalogLink).Select(row => row.ActionKey),
                Is.EqualTo(new[] { "skill.one", "skill.two" }));
            Assert.That(rows.Count(row => !row.HasCatalogLink), Is.EqualTo(1));
        }

        [Test]
        public void TimelineReturn_UsesStableStageIdWithoutFallingBackToAnotherStage()
        {
            var original = new SkillTimelinePhaseDef { PhaseId = "middle-hit" };
            var first = new SkillTimelinePhaseDef { PhaseId = "first-hit" };
            var reloadedMiddle = new SkillTimelinePhaseDef { PhaseId = "middle-hit" };
            var flow = new SkillFlowDef { Phases = new() { first, reloadedMiddle } };
            var stages = MobaSkillFlowStructure.Read(flow, 0);
            Assert.That(MobaSkillFlowWorkbench.FindTimelineReturnStage(stages, original, original.PhaseId)?.Phase,
                Is.SameAs(reloadedMiddle));
            Assert.That(MobaSkillFlowWorkbench.FindTimelineReturnStage(stages, original, "removed"), Is.Null);
            Assert.That(MobaSkillFlowWorkbench.FindTimelineReturnStage(stages, original, null), Is.Null);
            Assert.That(MobaSkillFlowWorkbench.FindTimelineReturnStage(stages, reloadedMiddle, null)?.Phase,
                Is.SameAs(reloadedMiddle));
            first.PhaseId = reloadedMiddle.PhaseId;
            Assert.That(MobaSkillFlowWorkbench.FindTimelineReturnStage(stages, original, original.PhaseId), Is.Null);
        }

        [UnityTest]
        public IEnumerator Workbench_RefreshedPreviewRendersAndTabSwitchReleasesScene()
        {
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("需要交互式 Unity 编辑器和图形设备。");

            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            const int skillId = 30050401;
            var window = ScriptableObject.CreateInstance<MobaSkillFlowWorkbench>();
            try
            {
                window.position = new Rect(40f, 40f, 1050f, 690f);
                window.SelectTarget(skillId, skillId, null);
                window.Show();
                var preview = (MobaSkillFlowCompositePreview)typeof(MobaSkillFlowWorkbench)
                    .GetField("_compositePreview", fields).GetValue(window);
                var viewportField = typeof(MobaSkillFlowCompositePreview).GetField("_viewport", fields);
                MobaSkillFlowPreviewViewport Viewport() => (MobaSkillFlowPreviewViewport)viewportField.GetValue(preview);
                var deadline = EditorApplication.timeSinceStartup + 5d;
                while (Viewport() == null && EditorApplication.timeSinceStartup < deadline)
                {
                    window.Repaint();
                    yield return null;
                }
                var original = Viewport();
                Assert.That(original?.Pose, Does.Contain("Gragas_Model_SpellE"));
                var composite = window.rootVisualElement.Q<IMGUIContainer>("skillflow-composite-preview");
                var sourceDetails = window.rootVisualElement.Query<Foldout>().ToList()
                    .Single(item => item.text == "阶段来源、逻辑打点与 HFSM 证据");
                Assert.That(sourceDetails.value, Is.False);
                Assert.That(composite.worldBound.yMax, Is.LessThan(window.rootVisualElement.worldBound.yMax));
                preview.SeekFrame(10);
                deadline = EditorApplication.timeSinceStartup + 5d;
                while (original.ActorPosition.z <= 0f && EditorApplication.timeSinceStartup < deadline)
                {
                    window.Repaint();
                    yield return null;
                }
                var position = original.ActorPosition;
                Assert.That(position.z, Is.GreaterThan(0f));

                Click("重新检查导出");
                Assert.That(original.HasActor, Is.False);
                deadline = EditorApplication.timeSinceStartup + 5d;
                while (Viewport() == null && EditorApplication.timeSinceStartup < deadline)
                {
                    window.Repaint();
                    yield return null;
                }
                var refreshed = Viewport();
                Assert.That(refreshed?.Pose, Does.Contain("Gragas_Model_SpellE"));
                Assert.That(refreshed, Is.Not.SameAs(original));
                Assert.That(preview.CurrentFrame, Is.EqualTo(10));
                Assert.That(refreshed.ActorPosition, Is.EqualTo(position));
                Click("完整管线");
                Assert.That(refreshed.HasActor, Is.False);
                Assert.That(Viewport(), Is.Null);
                Assert.That(preview.CurrentFrame, Is.EqualTo(10));
                Click("主时间轴");
                Assert.That(preview.CurrentFrame, Is.EqualTo(10));
            }
            finally { window.Close(); }

            void Click(string label)
            {
                var button = window.rootVisualElement.Query<Button>().ToList().Single(item => item.text == label);
                typeof(Clickable).GetMethod("Invoke", fields).Invoke(button.clickable, new object[] { null });
            }
        }

        [Test]
        public void ActionEditorSave_RefreshesBoundPreviewAtCurrentFrameWithoutAssetRefresh()
        {
            if (ActionEditorApp.CurrentSourceHasChanges() == true)
                Assert.Ignore("保留已打开时间轴的未保存内容。");

            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            const int skillId = 30050401;
            const string sourceFixture = "Packages/com.abilitykit.demo.moba.view.runtime/Resources/moba/action_timeline/skill_30050401.json";
            var oldTimeline = ActionEditorApp.TextAsset;
            var folder = MobaSkillFlowTimelineBinding.Folder + "/TimelinePreviewTest_" + System.Guid.NewGuid().ToString("N");
            var source = folder + "/timeline.json";
            var logic = folder + "/timeline.moba.logic.json";
            var window = ScriptableObject.CreateInstance<MobaSkillFlowWorkbench>();
            var flowAsset = ScriptableObject.CreateInstance<SkillFlowSO>();
            var workbenchType = typeof(MobaSkillFlowWorkbench);
            try
            {
                AssetDatabase.CreateFolder(MobaSkillFlowTimelineBinding.Folder, Path.GetFileName(folder));
                File.Copy(sourceFixture, source);
                AssetDatabase.ImportAsset(source, ImportAssetOptions.ForceSynchronousImport);
                ActionEditorApp.TextAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(source);
                ActionEditorApp.SaveAsset();
                AssetDatabase.ImportAsset(logic, ImportAssetOptions.ForceSynchronousImport);

                flowAsset.dataList = new[] { new SkillFlowDef { Id = skillId, Phases = new()
                {
                    new SkillTimelinePhaseDef { PhaseId = "preview-save", MobaLogicTimeline = AssetDatabase.LoadAssetAtPath<TextAsset>(logic) }
                } } };
                window.CreateGUI();
                window.SelectTarget(skillId, skillId, null);
                var serializedField = workbenchType.GetField("_serialized", members);
                (serializedField.GetValue(window) as SerializedObject)?.Dispose();
                serializedField.SetValue(window, new SerializedObject(flowAsset));
                workbenchType.GetField("_asset", members).SetValue(window, flowAsset);
                workbenchType.GetMethod("Rebuild", members).Invoke(window, null);

                var preview = (MobaSkillFlowCompositePreview)workbenchType.GetField("_compositePreview", members).GetValue(window);
                var snapshotField = typeof(MobaSkillFlowCompositePreview).GetField("_snapshot", members);
                MobaSkillFlowCompositePreview.Snapshot Snapshot() => (MobaSkillFlowCompositePreview.Snapshot)snapshotField.GetValue(preview);
                Assert.That(Snapshot()?.CastActionRequestMs, Is.Zero);
                preview.SeekFrame(10);
                var markers = ActionEditorApp.AssetData.groups.SelectMany(group => group.Tracks).SelectMany(track => track.Clips);
                markers.OfType<AbilityKit.ActionEditorImpl.ExecuteEffect>().Single(clip => clip.effectId == skillId).StartTime = 0.3f;
                ActionEditorApp.SaveAsset();

                Assert.That(workbenchType.GetField("_pendingTimelineExport", members).GetValue(window), Is.EqualTo(source));
                workbenchType.GetMethod("RefreshSavedTimelineExport", members).Invoke(window, null);
                Assert.That(Snapshot().Markers.Single(marker => marker.TriggerId == skillId).AtMs, Is.EqualTo(300));
                Assert.That(preview.CurrentFrame, Is.EqualTo(10));
            }
            finally
            {
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(flowAsset);
                ActionEditorApp.TextAsset = oldTimeline;
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void TrackClick_GragasSpansAndOverlappingMarkersIdentifyTheirSources()
        {
            const int skillId = 30050401;
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var source = $"{MobaSkillFlowTimelineBinding.Folder}/skill_{skillId}.json";
            var timeline = MobaSkillFlowTimelineBinding.ReadExport(MobaExplainPublishedContent.Absolute(source), out var visuals, out _);
            var dash = timeline.Events.Single(point => point.EffectId == skillId);
            var passive = timeline.Events.Single(point => point.EffectId == 30050001);
            const int delayedMs = 350;
            dash.AtMs = delayedMs;
            passive.AtMs = delayedMs;
            var snapshot = MobaSkillFlowCompositePreview.Build(timeline, content, visuals);
            Assert.That(snapshot.Motions.Single().StartMs, Is.EqualTo(delayedMs));
            Assert.That(MobaSkillFlowCompositePreview.DistanceAt(snapshot, delayedMs - 1), Is.Zero);
            Assert.That(MobaSkillFlowCompositePreview.DistanceAt(snapshot, delayedMs + 100), Is.GreaterThan(0f));
            var bounds = new Rect(20f, 40f, 1000f, 82f);
            float PointX(int atMs) => bounds.xMin + 58f + (bounds.width - 66f) * atMs / snapshot.DurationMs;
            var motion = MobaSkillFlowCompositePreview.HitTest(snapshot, bounds, new Vector2(PointX(delayedMs + 100), 90f));
            var effect = MobaSkillFlowCompositePreview.HitTest(snapshot, bounds, new Vector2(180f, 56f));
            var markers = MobaSkillFlowCompositePreview.HitTest(snapshot, bounds, new Vector2(PointX(delayedMs), 69f));
            Assert.That(motion.Single().Kind, Is.EqualTo(MobaSkillFlowCompositePreview.TrackKind.Motion));
            Assert.That(effect.Single().Kind, Is.EqualTo(MobaSkillFlowCompositePreview.TrackKind.Presentation));
            Assert.That(markers.Select(item => snapshot.Markers[item.Index].TriggerId), Is.EquivalentTo(new[] { 30050001, skillId }));
            Assert.That(MobaSkillFlowCompositePreview.HitTest(snapshot, bounds, new Vector2(PointX(delayedMs - 100), 90f)), Is.Empty);

            var window = ScriptableObject.CreateInstance<MobaSkillFlowWorkbench>();
            try
            {
                var panel = new VisualElement();
                window.DrawTrackSelection(panel, snapshot, source, motion);
                Assert.That(panel.Query<Button>().ToList().Single().tooltip, Is.EqualTo("Trigger #30050401"));
                window.DrawTrackSelection(panel, snapshot, source, effect);
                Assert.That(panel.Query<Button>().ToList().Single(item => item.text == "查看已发布特效模板").tooltip,
                    Is.EqualTo("特效模板 #90035003"));
                window.DrawTrackSelection(panel, snapshot, source, markers, selected: 1);
                Assert.That(panel.Query<Button>().ToList().Single(item => item.text == "打开 Trigger").tooltip,
                    Is.EqualTo($"Trigger #{snapshot.Markers[markers[1].Index].TriggerId}"));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void EffectPointLabel_DistinguishesHfsmRequestFromEffectAtTheSameTime()
        {
            var content = HfsmContent(11);
            Assert.That(MobaSkillFlowTimelineBinding.DescribeEffectPoint(11, 350, content), Is.EqualTo("350 ms · HFSM 请求 #11 · Windup"));
            Assert.That(MobaSkillFlowTimelineBinding.DescribeEffectPoint(12, 350, content), Is.EqualTo("350 ms · 执行效果 #12"));
        }

        [Test]
        public void TimelineReadModel_SeparatesCastRequestsAndInvalidEffectsFromRuleLinks()
        {
            var effect = new SkillTimelineEventDTO { AtMs = 200, EffectId = 11 };
            var request = new SkillTimelineEventDTO { AtMs = 100, RequestCastAction = true, EffectId = 99 };
            var hfsRequest = new SkillTimelineEventDTO { AtMs = 200, EffectId = 12 };
            var empty = new SkillTimelineEventDTO { AtMs = 150 };
            var invalid = new SkillTimelineEventDTO { AtMs = 160, EffectId = -1 };
            var timeline = new SkillTimelinePhaseDTO
            {
                Events = new[] { effect, null, request, hfsRequest, empty, invalid },
            };
            var content = HfsmContent(12, 99);

            var points = MobaSkillFlowTimelineBinding.ReadPoints(timeline).ToArray();
            Assert.That(points, Is.EqualTo(new[] { request, empty, invalid, effect, hfsRequest }));
            Assert.That(points.Select(MobaSkillFlowTimelineBinding.EffectTriggerId), Is.EqualTo(new[] { 0, 0, 0, 11, 12 }));
            Assert.That(points.Select(point => MobaSkillFlowTimelineBinding.DescribePoint(point, content)).ToArray(), Is.EqualTo(new[]
            {
                "100 ms · HFSM 请求施法动作",
                "150 ms · 执行效果 #0",
                "160 ms · 执行效果 #-1",
                "200 ms · 执行效果 #11",
                "200 ms · HFSM 请求 #12 · Windup",
            }));
            Assert.That(MobaSkillFlowTimelineBinding.ReadHfsmRequests(timeline, content), Is.EqualTo(new[] { request, hfsRequest }));
            Assert.That(MobaSkillFlowTimelineBinding.ReadHfsmRequests(null, content), Is.Empty);
            Assert.That(request.EffectId, Is.EqualTo(99));
        }

        private static MobaExplainPublishedContent HfsmContent(params int[] ids)
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = JObject.FromObject(new { Triggers = ids.Select(id => new { TriggerId = id, Name = "Windup",
                Actions = new[] { new { ActionId = TriggeringConstants.GetActionId(TriggeringConstants.Actions.SetHfsmParameter).Value } } }) });
            content.Load(table => table == MobaExplainPublishedContent.Triggers ? aggregate.ToString() : "[]");
            Assert.That(content.Issues, Is.Empty);
            return content;
        }

        [Test]
        public void ReviewCursor_PausesAndKeepsFrameUntilTheSourceOrStageChanges()
        {
            using var preview = new MobaSkillFlowCompositePreview();
            preview.SelectTimeline(8, 9, "cast", "source-a");
            preview.Configure(new MobaSkillFlowCompositePreview.Snapshot { DurationMs = 1000 }, 0, 8, null, false);
            preview.SeekFrame(12);
            Assert.That(preview.CurrentTimeMs, Is.EqualTo(400));
            typeof(MobaSkillFlowCompositePreview).GetMethod("TogglePlaying", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(preview, null);
            Assert.That(preview.IsPlaying, Is.True);

            preview.Suspend();
            preview.SelectTimeline(8, 9, "cast", "source-a");
            Assert.That(preview.IsPlaying, Is.False);
            Assert.That(preview.CurrentFrame, Is.EqualTo(12));
            preview.Configure(new MobaSkillFlowCompositePreview.Snapshot { DurationMs = 250 }, 0, 8, null, false);
            Assert.That(preview.CurrentFrame, Is.EqualTo(8));
            Assert.That(preview.CurrentTimeMs, Is.EqualTo(250));

            preview.SelectTimeline(8, 9, "cast", "source-b");
            Assert.That(preview.CurrentFrame, Is.Zero);
            preview.Configure(new MobaSkillFlowCompositePreview.Snapshot { DurationMs = 1000 }, 0, 8, null, false);
            preview.SeekFrame(5);
            preview.SelectTimeline(8, 9, "another-stage", "source-b");
            Assert.That(preview.CurrentFrame, Is.Zero);
        }

        [Test]
        public void PresentationTrack_OnlyDrawsEnabledTimedClipsAndDistinguishesActionsFromEffects()
        {
            var animation = new ClipDto
            {
                type = "AbilityKit.ActionEditorImpl.PlayAnimation", start = 0.125f, length = 0.25f,
                args = { ["clipKey"] = "Cast" },
            };
            var effect = new ClipDto { start = 0.25f, length = 0.5f, args = { ["presentationTemplateId"] = "17" } };
            var presentation = new SkillAssetDto
            {
                groups =
                {
                    new GroupDto { active = false, tracks = { new TrackDto { active = true, clips = { animation } } } },
                    new GroupDto
                    {
                        active = true,
                        tracks =
                        {
                            new TrackDto { active = false, clips = { effect } },
                            new TrackDto { active = true, clips = { animation, effect, new ClipDto() } },
                        },
                    },
                },
            };

            var spans = MobaSkillFlowCompositePreview.Build(new SkillTimelinePhaseDTO { DurationMs = 800 }, null, presentation).Presentation;
            Assert.That(spans, Has.Length.EqualTo(2));
            Assert.That(spans[0].Animation, Is.True);
            Assert.That(spans[0].Label, Is.EqualTo("Cast"));
            Assert.That(spans[0].StartMs, Is.EqualTo(125f));
            Assert.That(spans[0].EndMs, Is.EqualTo(375f));
            Assert.That(spans[1].Animation, Is.False);
            Assert.That(spans[1].Label, Is.EqualTo("特效 #17"));
        }

        [Test]
        public void Viewport_GragasCastSamplesPoseMotionAndEffectWhenSeekingBothWays()
        {
            const int skillId = 30050401;
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var source = $"{MobaSkillFlowTimelineBinding.Folder}/skill_{skillId}.json";
            var sourcePath = MobaExplainPublishedContent.Absolute(source);
            var timeline = MobaSkillFlowTimelineBinding.ReadExport(sourcePath, out var visuals, out var export);
            var snapshot = MobaSkillFlowCompositePreview.Build(timeline, content, visuals);
            Assert.That(snapshot.Presentation, Has.Length.EqualTo(1));
            Assert.That(snapshot.Presentation[0].Label, Is.EqualTo("特效 #90035003"));
            var model = MobaSkillFlowWorkbench.FindPreviewModel(content, skillId);
            var sceneCount = EditorSceneManager.previewSceneCount;

            using (var viewport = new MobaSkillFlowPreviewViewport(model, skillId, export,
                       MobaSkillFlowWorkbench.IsSkillCastPreviewSource(skillId, source)))
            {
                Assert.That(viewport.HasActor, Is.True, viewport.Warnings);
                var start = MobaSkillFlowCompositePreview.SampleAt(snapshot, 0);
                viewport.Sample(snapshot, start);
                Assert.That(viewport.Pose, Does.StartWith("HFSM 施法绑定参考").And.Contain("Gragas_Model_SpellE"));
                Assert.That(viewport.ActiveEffects, Is.EqualTo(1), viewport.Warnings);
                var during = MobaSkillFlowCompositePreview.SampleAt(snapshot, 10);
                viewport.Sample(snapshot, during);
                Assert.That(viewport.Pose, Does.Contain("Gragas_Model_SpellE"));
                Assert.That(viewport.ActorPosition.z, Is.GreaterThan(0f));
                Assert.That(viewport.ActorPosition.z, Is.EqualTo(during.ActorDistance).Within(0.001f));
                Assert.That(viewport.ActiveEffects, Is.EqualTo(1), viewport.Warnings);

                viewport.Sample(snapshot, MobaSkillFlowCompositePreview.SampleAt(snapshot, 40));
                Assert.That(viewport.ActiveEffects, Is.Zero);
                viewport.Sample(snapshot, during);
                Assert.That(viewport.ActiveEffects, Is.EqualTo(1), viewport.Warnings);
                viewport.Sample(snapshot, start);
                Assert.That(viewport.ActorPosition.z, Is.EqualTo(start.ActorDistance).Within(0.001f));
                Assert.That(viewport.Pose, Does.Contain("Gragas_Model_SpellE"));
            }
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(sceneCount));
        }

        [Test]
        public void Viewport_MissingModelFallsBackWithoutCreatingScene()
        {
            var sceneCount = EditorSceneManager.previewSceneCount;
            using var viewport = new MobaSkillFlowPreviewViewport(0, 1, null, false);
            Assert.That(viewport.HasActor, Is.False);
            Assert.That(viewport.Warnings, Does.Contain("角色模型"));
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(sceneCount));
        }

        [Test]
        public void PreviewSource_DoesNotTreatOtherSkillOrStageExportsAsCastTime()
        {
            var folder = MobaSkillFlowTimelineBinding.Folder;
            Assert.That(MobaSkillFlowWorkbench.IsSkillCastPreviewSource(17, $"{folder}/skill_17.json"), Is.True);
            Assert.That(MobaSkillFlowWorkbench.IsSkillCastPreviewSource(17, $"{folder}/skill_18.json"), Is.False);
            Assert.That(MobaSkillFlowWorkbench.IsSkillCastPreviewSource(17, $"{folder}/flow_17_timeline_stage.json"), Is.False);
        }

        [Test]
        public void Build_OrdersEqualTimeMarkersWithoutLookingUpCastRequestsOrEmptyEffects()
        {
            var timeline = new SkillTimelinePhaseDTO
            {
                DurationMs = 500,
                Events = new[]
                {
                    new SkillTimelineEventDTO { AtMs = 200, EffectId = 31 },
                    null,
                    new SkillTimelineEventDTO { AtMs = 100, EffectId = 99, RequestCastAction = true },
                    new SkillTimelineEventDTO { AtMs = 150 },
                    new SkillTimelineEventDTO { AtMs = 200, EffectId = 32 },
                },
            };
            var snapshot = MobaSkillFlowCompositePreview.Build(timeline, null);

            Assert.That(snapshot.CastActionRequestMs, Is.EqualTo(100));
            Assert.That(snapshot.Markers.Select(marker => marker.TriggerId), Is.EqualTo(new[] { 0, 31, 32 }));
            Assert.That(snapshot.Markers[0].Name, Does.Not.Contain("未加载计划"));
            Assert.That(snapshot.Markers.Skip(1).All(marker => marker.Name.Contains("未加载计划")), Is.True);
            Assert.That(MobaSkillFlowCompositePreview.Build(null, null).Markers, Is.Empty);
        }

        [Test]
        public void Build_ReadsNamedDashAndCreatesApproximatePreviewSegment()
        {
            var timeline = new SkillTimelinePhaseDTO
            {
                DurationMs = 1000,
                Events = new[] { new SkillTimelineEventDTO { AtMs = 200, EffectId = 17 } },
            };
            var rule = JObject.Parse(@"{
                'id': 17,
                'actions': [{ 'type': 'dash', 'duration_ms': 350, 'move_to_aim_position': true }]
            }");

            var snapshot = MobaSkillFlowCompositePreview.Build(timeline, NamedMotionContent(rule));

            Assert.That(snapshot.Motions, Has.Length.EqualTo(1));
            Assert.That(snapshot.Motions[0].TriggerId, Is.EqualTo(17));
            Assert.That(snapshot.Motions[0].StartMs, Is.EqualTo(200));
            Assert.That(snapshot.Motions[0].EndMs, Is.EqualTo(550));
            Assert.That(snapshot.Motions[0].Distance, Is.EqualTo(6f));
            Assert.That(snapshot.Motions[0].Approximate, Is.True);
        }

        [Test]
        public void Build_ReadsCompiledActionIdAndUsesSpeedForDashDistance()
        {
            var timeline = new SkillTimelinePhaseDTO
            {
                DurationMs = 1200,
                Events = new[] { new SkillTimelineEventDTO { AtMs = 100, EffectId = 18 } },
            };
            var rule = new JObject
            {
                ["TriggerId"] = 18,
                ["Actions"] = new JArray
                {
                    new JObject
                    {
                        ["ActionId"] = (int)TriggeringConstants.DashId.Value,
                        ["Args"] = new JObject
                        {
                            ["speed"] = new JObject { ["Kind"] = "Const", ["ConstValue"] = 10f },
                            ["duration"] = new JObject { ["Kind"] = "Const", ["ConstValue"] = 400f },
                        },
                    },
                },
            };

            var snapshot = MobaSkillFlowCompositePreview.Build(timeline, CompiledMotionContent(rule));

            Assert.That(snapshot.Motions, Has.Length.EqualTo(1));
            Assert.That(snapshot.Motions[0].EndMs, Is.EqualTo(500));
            Assert.That(snapshot.Motions[0].Distance, Is.EqualTo(4f).Within(0.001f));
            Assert.That(snapshot.Motions[0].Approximate, Is.False);
        }

        [Test]
        public void SampleAt_ReportsCumulativeMotionAndTriggeredMarkers()
        {
            var timeline = new SkillTimelinePhaseDTO
            {
                DurationMs = 1000,
                Events = new[]
                {
                    new SkillTimelineEventDTO { AtMs = 100, EffectId = 17 },
                    new SkillTimelineEventDTO { AtMs = 700, EffectId = 18 },
                },
            };
            var first = JObject.Parse(@"{ 'id': 17, 'actions': [{ 'type': 'dash', 'duration_ms': 200, 'speed': 10 }] }");
            var second = JObject.Parse(@"{ 'id': 18, 'actions': [{ 'type': 'blink', 'dist': 3 }] }");
            var snapshot = MobaSkillFlowCompositePreview.Build(timeline, NamedMotionContent(first, second));

            var sample = MobaSkillFlowCompositePreview.SampleAt(snapshot, 21);

            Assert.That(sample.TimeMs, Is.EqualTo(700));
            Assert.That(sample.ActorDistance, Is.EqualTo(5f).Within(0.001f));
            Assert.That(sample.ActiveMotions, Has.Length.EqualTo(1));
            Assert.That(sample.ActiveMotions[0].Kind,
                Is.EqualTo(MobaSkillFlowCompositePreview.MotionKind.Blink));
            Assert.That(sample.TriggeredMarkers, Has.Length.EqualTo(2));
        }

        [TestCase("Sequence", true)]
        [TestCase("Succeed", false)]
        [TestCase("Random", false)]
        public void Build_UsesEffectiveTreeWithoutTreatingPossibleActionsAsImmediate(string kind, bool immediate)
        {
            var action = JObject.Parse(@"{ 'Args': { 'speed': { 'Kind':'Const', 'ConstValue':10 }, 'duration_ms': { 'Kind':'Const', 'ConstValue':200 } } }");
            action["ActionId"] = TriggeringConstants.DashId.Value;
            var rule = new JObject
            {
                ["TriggerId"] = 17,
                ["Actions"] = new JArray(action.DeepClone()),
                ["ExecutionRoot"] = new JObject { ["Kind"] = kind, ["Children"] = new JArray(
                    new JObject { ["Kind"] = "Action", ["Action"] = action }) },
            };
            var snapshot = MobaSkillFlowCompositePreview.Build(MotionTimeline(), CompiledMotionContent(rule));
            Assert.That(snapshot.Motions, Has.Length.EqualTo(immediate ? 1 : 0));
            Assert.That(snapshot.Markers.Single().Name.Contains("需实演"), Is.EqualTo(!immediate));
        }

        [TestCase("Delayed", "{ 'Kind':'Const', 'ConstValue':10 }", false)]
        [TestCase("Immediate", "{ 'Kind':'Const', 'ConstValue':10, 'Offset':2 }", false)]
        [TestCase("Immediate", "{ 'Kind':'PayloadField', 'FieldId':1, 'ConstValue':10 }", false)]
        [TestCase("Immediate", "{ 'Kind':'Const', 'ConstValue':10 }", true)]
        public void Build_DoesNotGuessScheduledOrDynamicMotion(string schedule, string speed, bool immediate)
        {
            var action = new JObject
            {
                ["ActionId"] = TriggeringConstants.DashId.Value,
                ["ScheduleMode"] = schedule,
                ["ScheduleParam"] = 100,
                ["Args"] = new JObject { ["speed"] = JObject.Parse(speed),
                    ["duration_ms"] = new JObject { ["Kind"] = "Const", ["ConstValue"] = 200 } },
            };
            var snapshot = MobaSkillFlowCompositePreview.Build(MotionTimeline(), CompiledMotionContent(
                new JObject { ["TriggerId"] = 17, ["Actions"] = new JArray(action) }));
            Assert.That(snapshot.Motions, Has.Length.EqualTo(immediate ? 1 : 0));
            Assert.That(snapshot.Markers.Single().Name.Contains("需实演"), Is.EqualTo(!immediate));
        }

        private static SkillTimelinePhaseDTO MotionTimeline() => new SkillTimelinePhaseDTO
        {
            DurationMs = 1000,
            Events = new[] { new SkillTimelineEventDTO { AtMs = 100, EffectId = 17 } },
        };

        private static MobaExplainPublishedContent CompiledMotionContent(params JObject[] rules)
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = new JObject { ["Triggers"] = new JArray(rules) };
            content.Load(table => table == MobaExplainPublishedContent.Triggers ? aggregate.ToString() : "[]");
            Assert.That(content.Issues, Is.Empty);
            return content;
        }

        private static MobaExplainPublishedContent NamedMotionContent(params JObject[] rules)
        {
            var content = new MobaExplainPublishedContent();
            var sources = rules.ToDictionary(rule => $"ability/rules/{rule.Value<int>("id")}.json", rule => rule.ToString());
            content.Load(table => table == MobaExplainPublishedContent.Triggers ? "{\"Triggers\":[]}" : "[]",
                sources.Keys, path => sources[path]);
            Assert.That(content.Issues, Is.Empty);
            return content;
        }
    }
}

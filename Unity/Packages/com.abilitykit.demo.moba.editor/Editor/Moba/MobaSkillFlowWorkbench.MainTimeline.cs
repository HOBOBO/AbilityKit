using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.ActionEditorImpl;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Editor;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Triggering.Runtime.Config.Plans;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using ActionEditorApp = NBC.ActionEditor.App;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        [SerializeField] private bool _preferFullPipeline;
        private Button _mainTimelineTab;
        private ScrollView _mainTimeline;
        private MobaSkillFlowStructure _mainTimelineStage;
        private readonly MobaSkillFlowCompositePreview _compositePreview = new MobaSkillFlowCompositePreview();
        internal MobaSkillFlowCompositePreview SelectedStagePreview { get; } = new MobaSkillFlowCompositePreview();
        private static TimelineReturn _timelineReturn;
        private TimelineReturn _returnedTimelineTrial;
        private Button _timelineTrialButton;
        private string _pendingTimelineExport;

        internal static void ClearTimelineReturn() => _timelineReturn = null;

        private sealed class TimelineReturn
        {
            internal MobaSkillFlowWorkbench Window;
            internal int SkillId;
            internal int FlowId;
            internal SkillPhaseDef Phase;
            internal string PhaseId;
            internal string Source;
            internal int Frame;
            internal bool Full;
            internal MobaTimelineTrial Trial;
            internal int FollowEffectOnReturn;
        }

        [InitializeOnLoadMethod]
        private static void RegisterTimelineReturn() => NBC.ActionEditor.HeaderGUI.DrawSourceNavigation += DrawTimelineReturn;

        private static void DrawTimelineReturn()
        {
            var context = _timelineReturn;
            if (context == null || context.Window == null || !IsOpenTimelineSource(context.Source)) return;
            if (GUILayout.Button(new GUIContent("逻辑打点 ▾", "按阶段内时间列出可执行的效果与 HFSM 请求。"),
                    EditorStyles.toolbarButton, GUILayout.ExpandWidth(false)))
                context.Window.ShowTimelinePointMenu(context.Source);
            var save = GUILayout.Button(new GUIContent("保存并回预览", "保存 ActionEditor 源并导出逻辑与表现，回到原检查帧；不发布 Flow。"),
                EditorStyles.toolbarButton, GUILayout.ExpandWidth(false));
            var back = GUILayout.Button(new GUIContent("返回技能管线", "回到原检查帧，只看磁盘导出；不保存或发布。"),
                EditorStyles.toolbarButton, GUILayout.ExpandWidth(false));
            if (!save && !back) return;
            EditorApplication.delayCall += () =>
            {
                if (context != _timelineReturn || context.Window == null || !IsOpenTimelineSource(context.Source)) return;
                if (ActionEditorApp.IsPlay) ActionEditorApp.Pause(true);
                if (save)
                {
                    try
                    {
                        if (EditorApplication.isPlayingOrWillChangePlaymode)
                            throw new InvalidOperationException("请退出播放模式后再保存配置。");
                        ActionEditorApp.AutoSave();
                        MobaSkillFlowTimelineBinding.ReadExport(Absolute(context.Source));
                    }
                    catch (Exception error)
                    {
                        EditorUtility.DisplayDialog("时间轴未更新到预览", $"保存或导出校验失败，请留在 ActionEditor 检查。\n{error.Message}", "关闭");
                        return;
                    }
                }
                context.Window.Run(() => context.Window.ReturnToTimeline(context));
            };
        }

        private void ShowTimelinePointMenu(string source)
        {
            _content.Refresh();
            var menu = new GenericMenu { allowDuplicateNames = true };
            var clips = ActionEditorApp.AssetData.groups.Where(group => group != null && group.IsActive)
                .SelectMany(group => group.Tracks).Where(track => track != null && track.IsActive)
                .SelectMany(track => track.Clips).Where(clip => clip is RequestCastAction || clip is ExecuteEffect effect && effect.effectId > 0)
                .OrderBy(clip => clip.StartTime).ToArray();
            if (clips.Length == 0) menu.AddDisabledItem(new GUIContent("没有启用的逻辑打点"));
            if (!clips.Any(clip => clip is RequestCastAction || clip is ExecuteEffect effect &&
                MobaSkillFlowTimelineBinding.ContainsHfsmRequest(_content.Find(Triggers, effect.effectId))))
                menu.AddDisabledItem(new GUIContent("此时间轴没有显式 HFSM 请求"));
            foreach (var clip in clips)
            {
                var atMs = (int)Math.Round((double)clip.StartTime * 1000, MidpointRounding.AwayFromZero);
                var title = clip is ExecuteEffect effect
                    ? MobaSkillFlowTimelineBinding.DescribeEffectPoint(effect.effectId, atMs, _content.Find(Triggers, effect.effectId))
                    : $"{atMs} ms · HFSM 请求施法动作";
                menu.AddItem(new GUIContent(title.Replace('/', '／')), ReferenceEquals(ActionEditorApp.FistSelect, clip), () =>
                {
                    if (IsOpenTimelineSource(source)) SelectActionEditorPoint(clip);
                });
            }
            menu.ShowAsContext();
        }

        private static void SelectActionEditorPoint(NBC.ActionEditor.Clip clip)
        {
            if (ActionEditorApp.IsPlay) ActionEditorApp.Pause(true);
            ActionEditorApp.Select(clip == null ? null : new NBC.ActionEditor.IDirectable[] { clip });
            if (clip != null) ActionEditorApp.Seek(clip.StartTime);
            ActionEditorApp.Window?.Repaint();
        }

        internal static void OpenTimelineTrial(MobaTimelineTrial trial, int time)
        {
            Open(trial.Baseline.SkillId, trial.FlowId, trial.PhaseId);
            var window = GetWindow<MobaSkillFlowWorkbench>();
            var stage = window._selected;
            var source = RequireTrialSource(stage, trial.PhaseId);
            MobaSkillFlowTimelineBinding.ReadExport(Absolute(source));
            window.OpenBoundTimeline(stage, source, full: true, effectId: trial.Rule.ConfigId, atMs: time, trial: trial);
        }

        private static string RequireTrialSource(MobaSkillFlowStructure stage, string phaseId)
        {
            if (stage?.Phase is not SkillTimelinePhaseDef timeline || timeline.PhaseId != phaseId || timeline.MobaLogicTimeline == null)
                throw new InvalidDataException("仅支持绑定 ActionEditor 且可唯一定位的时间轴阶段。");
            return MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(timeline.MobaLogicTimeline))
                ?? throw new InvalidDataException("找不到该打点绑定的 ActionEditor 作者源。");
        }

        private void CompareTimelineTrial()
        {
            RequireEdit();
            var context = CurrentTimelineTrial() ?? throw new InvalidOperationException("请返回原阶段后再试跑。");
            if (IsOpenTimelineSource(context.Source) && ActionEditorApp.CurrentSourceHasChanges() != false)
                throw new InvalidOperationException("ActionEditor 尚有未保存修改，请先保存并回预览。");
            var trial = context.Trial;
            var asset = MobaFlowDraftPreview.ImportAuthorSource();
            if (EditorUtility.IsDirty(asset)) throw new InvalidOperationException("请先处理 SkillFlowCO 的未保存修改。");
            var index = Array.FindIndex(asset.dataList, flow => flow?.Id == trial.FlowId);
            var stage = index < 0 ? null : FindTimelineReturnStage(
                MobaSkillFlowStructure.Read(asset.dataList[index], index).SelectMany(item => item.Flatten()), context.Phase, trial.PhaseId);
            if (!string.Equals(RequireTrialSource(stage, trial.PhaseId), context.Source, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("阶段已改绑，请从原用例重新定位打点。");
            MobaSkillFlowTimelineBinding.ReadExport(Absolute(context.Source));
            var draft = trial.Baseline.Recompile(asset.dataList);
            trial.Compare(draft);
            MobaSkillPreviewWindow.OpenDraftComparison(draft, $"#{_skillId} {Skill?["Name"]}", trial: trial);
        }

        private TimelineReturn CurrentTimelineTrial() => _returnedTimelineTrial is { } context &&
            _skillId == context.SkillId && _flowId == context.FlowId && _selected?.Phase?.PhaseId == context.PhaseId ? context : null;

        private void OpenBoundTimeline(MobaSkillFlowStructure stage, string source, bool full, int effectId = 0, int atMs = 0,
            bool castAction = false, MobaTimelineTrial trial = null, bool followEffectOnReturn = false)
        {
            var preview = full ? SelectedStagePreview : _compositePreview;
            preview.Pause();
            _timelineReturn = null;
            _returnedTimelineTrial = null;
            UpdateStatus();
            OpenTimelineSource(source);
            if (!IsOpenTimelineSource(source))
            {
                if (trial != null) throw new InvalidOperationException("未打开原时间轴源。");
                return;
            }
            _timelineReturn = new TimelineReturn
            {
                Window = this, SkillId = _skillId, FlowId = _flowId, Phase = stage.Phase,
                PhaseId = stage.Phase.PhaseId, Source = source, Frame = preview.CurrentFrame, Full = full, Trial = trial,
                FollowEffectOnReturn = followEffectOnReturn ? effectId : 0
            };
            if (effectId > 0 || castAction)
            {
                NBC.ActionEditor.Clip clip = castAction
                    ? ActionEditorApp.AssetData.groups.Where(group => group != null && group.IsActive)
                        .SelectMany(group => group.Tracks).Where(track => track != null && track.IsActive)
                        .SelectMany(track => track.Clips).OfType<RequestCastAction>().FirstOrDefault()
                    : MobaExplainWorkbenchTools.FindTimelinePoint(ActionEditorApp.AssetData, effectId, followEffectOnReturn ? (int?)null : atMs);
                SelectActionEditorPoint(clip);
                if (clip == null && trial != null)
                {
                    _timelineReturn = null;
                    throw new InvalidDataException("ActionEditor 源中没有与发布时点唯一匹配的打点。");
                }
                if (clip == null) ActionEditorApp.Window?.ShowNotification(new GUIContent(followEffectOnReturn
                    ? "发射打点缺失或有多个，请从「逻辑打点」选择。"
                    : "当前源无唯一匹配。若已改时间，请从「逻辑打点」选择。"));
            }
            ActionEditorApp.Window?.Repaint();
        }

        private void ReturnToTimeline(TimelineReturn context)
        {
            Show();
            Focus();
            var asset = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
            var flows = asset?.dataList ?? Array.Empty<SkillFlowDef>();
            var index = Array.FindIndex(flows, flow => flow?.Id == context.FlowId);
            var stage = index < 0 ? null : FindTimelineReturnStage(
                MobaSkillFlowStructure.Read(flows[index], index).SelectMany(item => item.Flatten()),
                context.Phase, context.PhaseId);
            if (!(stage?.Phase is SkillTimelinePhaseDef timeline) || timeline.MobaLogicTimeline == null ||
                !string.Equals(MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(timeline.MobaLogicTimeline)),
                    context.Source, StringComparison.OrdinalIgnoreCase))
            {
                SetMessage("未返回：原阶段已删除、无法唯一定位或已改绑；没有跳到其他阶段。");
                return;
            }

            _skillId = context.SkillId;
            _flowId = context.FlowId;
            _phaseId = stage.Phase.PhaseId;
            _preferFullPipeline = context.Full;
            _showComparison = false;
            _showSkillPicker = false;
            _discardSelectedReference = true;
            _diagnosticStagePath = stage.Path;
            _returnedTimelineTrial = context.Trial == null ? null : context;
            if (string.Equals(_pendingTimelineExport, context.Source, StringComparison.OrdinalIgnoreCase))
                CancelTimelineExportRefresh();
            Load();
            var preview = !_preferFullPipeline && _mainTimelineStage != null ? _compositePreview : SelectedStagePreview;
            preview.SeekFrame(context.Frame);
            if (context.FollowEffectOnReturn > 0)
            {
                var fromDisk = ActionEditorApp.CurrentSourceHasChanges() == true ? "（仍有未保存修改，仅查看磁盘导出）" : "";
                SkillTimelineEventDTO point;
                try
                {
                    var configured = MobaSkillFlowTimelineBinding.ReadExport(Absolute(context.Source));
                    point = MobaProjectileDraft.FindUniqueEffectPoint(configured, context.FollowEffectOnReturn);
                }
                catch (Exception error)
                {
                    SetMessage($"已返回原阶段，无法读取时间轴导出：{error.Message}");
                    return;
                }
                if (point != null) preview.SeekTimeMs(point.AtMs);
                SetMessage(point == null ? $"已返回原阶段。发射打点缺失或有多个，未自动跳帧{fromDisk}。"
                    : $"已返回发射阶段并定位 {point.AtMs} ms 的打点{fromDisk}；未发布 Flow、未重跑战斗。");
                return;
            }
            SetMessage(ActionEditorApp.CurrentSourceHasChanges() == true
                ? "已返回原检查帧。ActionEditor 仍有未保存修改，当前仅显示磁盘导出。"
                : context.Trial != null ? "已读取导出；可用原用例对照时点与实演，未发布 Flow。"
                    : "已返回原检查帧并重读磁盘导出；未发布 Flow、未重跑战斗。");
        }

        internal static MobaSkillFlowStructure FindTimelineReturnStage(IEnumerable<MobaSkillFlowStructure> stages,
            SkillPhaseDef phase, string phaseId)
        {
            if (string.IsNullOrWhiteSpace(phaseId)) return stages.FirstOrDefault(stage => ReferenceEquals(stage.Phase, phase));
            var matches = stages.Where(stage => string.Equals(stage.Phase.PhaseId?.Trim(), phaseId.Trim(), StringComparison.Ordinal))
                .Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private static bool IsOpenTimelineSource(string source) => ActionEditorApp.Window != null &&
            ActionEditorApp.TextAsset != null && ActionEditorApp.AssetData != null &&
            string.Equals(AssetDatabase.GetAssetPath(ActionEditorApp.TextAsset), source, StringComparison.OrdinalIgnoreCase);

        private static string DescribeTimelineSource(string source)
        {
            bool? changed = null;
            try { if (IsOpenTimelineSource(source)) changed = ActionEditorApp.CurrentSourceHasChanges(); }
            catch (Exception) { }
            return changed switch
            {
                true => "作者源：ActionEditor 有未保存修改；下方只读磁盘导出。",
                false => "作者源：当前 ActionEditor 内容与打开／最近写入的源一致。",
                _ => "作者源：仅检查磁盘；未核对 ActionEditor 内存修改。"
            };
        }

        internal static bool CanSummarizeMainTimeline(JObject skill, SkillFlowDef flow)
        {
            if (skill == null || flow == null || flow.Id <= 0 || flow.Id != skill.Value<int>("CastFlowId") ||
                skill.Value<int>("PreCastFlowId") > 0 || flow.Phases == null || flow.Phases.Count == 0 ||
                !(flow.Phases[flow.Phases.Count - 1] is SkillTimelinePhaseDef)) return false;

            return flow.Phases.Take(flow.Phases.Count - 1).All(phase =>
                phase is SkillChecksPhaseDef or SkillRulePlanPhaseDef or SkillEconomyPhaseDef or SkillCommitPointPhaseDef);
        }

        private void ShowPipeline(bool full)
        {
            _preferFullPipeline = full;
            ShowComparison(false);
        }

        private void DrawMainTimeline()
        {
            _compositePreview.Suspend();
            _mainTimeline.Clear();
            var stage = _mainTimelineStage;
            if (!(stage?.Phase is SkillTimelinePhaseDef))
            {
                _compositePreview.Dispose();
                return;
            }

            var card = Panel(inset: true);
            var prelude = _flow.Phases.Take(_flow.Phases.Count - 1).Select(phase =>
                MobaExplainSkillFlowSection.PhaseLabel(phase.PhaseType)).ToArray();
            var owners = Consumers(_content.Rows(Skills), _flowId).ToArray();
            if (owners.Length > 1)
                card.Add(new HelpBox($"此 Flow 被 {owners.Length} 个技能引用，改动不会只作用于当前技能。", HelpBoxMessageType.Warning));

            var binding = _serialized?.FindProperty(stage.Path)?.FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline));
            var isExternal = TimelineIsExternal(binding);
            var boundLogic = binding?.objectReferenceValue as TextAsset;
            var logicPath = boundLogic != null ? AssetDatabase.GetAssetPath(boundLogic) : null;
            var source = MobaSkillFlowTimelineBinding.SourcePathForLogic(logicPath);
            var hasSource = source != null && File.Exists(Absolute(source));
            SelectInspectionTimeline(_compositePreview, stage, logicPath);
            var links = Row();
            links.Add(Heading("主时间轴", 14));
            if (hasSource)
                links.Add(MobaWorkbenchStyle.ActionButton(() => Run(() => OpenBoundTimeline(stage, source, full: false)),
                    "打开 ActionEditor", "编辑此阶段的逻辑与表现时间轴。", primary: true));
            if (source != null)
            {
                links.Add(MobaWorkbenchStyle.ActionButton(() => Run(ReloadTimelineExports), "重新检查导出",
                    "暂停预览并重读磁盘导出；保留当前阶段的检查帧，不保存或发布。"));
            }
            links.Add(MobaWorkbenchStyle.ActionButton(() => JumpToDiagnostic(_flowId, stage.Path), "阶段参数"));
            card.Add(links);

            SkillTimelinePhaseDTO configured = null;
            SkillAssetDto presentation = null;
            string presentationJson = null;
            if (!isExternal)
            {
                card.Add(LabelText("旧版内联 · 逻辑打点来自 SkillFlowCO", bold: true));
                var migrate = new Button(() => Run(() => ConvertInlineTimeline(stage))) { text = "迁移到 ActionEditor…" };
                migrate.SetEnabled(CanEdit);
                card.Add(migrate);
                card.Add(LabelText("拖动时间尺上的打点，或在下方输入精确毫秒。同一时刻的打点保持原顺序。"));
                var ruler = new InlineTimelineRuler(() => ResolveMainInlineTimeline(stage), () => CanEdit, () =>
                {
                    UpdateStatus();
                    Repaint();
                });
                card.Add(new IMGUIContainer(() => DrawInlineTimelineDuration(stage, ruler)));
                card.Add(ruler);
                card.Add(new IMGUIContainer(() => DrawInlineTimelineEditor(stage, ruler)));
                card.Add(new IMGUIContainer(() => DrawTimelineHfsmRequests(((SkillTimelinePhaseDef)stage.Phase).Timeline,
                    "当前内联打点")));
                ruler.Refresh();
            }
            else if (!hasSource)
            {
                card.Add(new HelpBox(boundLogic == null ? "已绑定的逻辑导出丢失，请定位阶段检查绑定。"
                    : "无法定位当前绑定的 ActionEditor 源，请定位阶段检查绑定。", HelpBoxMessageType.Warning));
            }
            else
            {
                card.Add(LabelText(DescribeTimelineSource(source)));
                try
                {
                    configured = MobaSkillFlowTimelineBinding.ReadExport(Absolute(source), out presentation, out presentationJson);
                }
                catch (Exception error)
                {
                    card.Add(new HelpBox("无法读取有效的双通道导出：" + error.Message, HelpBoxMessageType.Warning));
                }
            }

            if (configured != null)
            {
                var canSampleCast = IsSkillCastPreviewSource(_skillId, source);
                var sourceStatus = LabelText($"{Path.GetFileNameWithoutExtension(source)} · 磁盘配对导出 · {configured.DurationMs} ms · 非战斗实演");
                sourceStatus.tooltip = source + "\n当前时间以阶段起点为 0 ms；不执行 Trigger、HFSM 或命中。";
                card.Add(sourceStatus);
                if (!canSampleCast && File.Exists(Absolute($"{MobaSkillFlowTimelineBinding.Folder}/skill_{_skillId}.moba.presentation.json")))
                    card.Add(new HelpBox("阶段演出和技能实战使用的演出来源不同；此处只预览本阶段。", HelpBoxMessageType.Warning));
                AddTrackInspection(card, stage, _compositePreview, configured, presentation, source, presentationJson, compact: false);
                DrawTimelinePoints(card, configured, stage, source);
            }
            var details = new Foldout { text = "阶段来源、逻辑打点与 HFSM 证据", value = false };
            details.Add(LabelText(prelude.Length == 0 ? "施法流程从时间轴开始。" : $"时间轴前：{string.Join(" → ", prelude)}"));
            if (configured != null)
            {
                details.Add(new IMGUIContainer(() => DrawTimelineHfsmRequests(configured, "当前逻辑导出")));
            }
            DrawMainTimelinePresentation(details, logicPath);
            card.Add(details);
            _mainTimeline.Add(card);
            DrawMainTimelinePlaytest();
        }

        private bool IsInspectedTimelineSource(string source)
        {
            if (_showComparison || source == null) return false;
            var stage = !_preferFullPipeline && _mainTimelineStage != null ? _mainTimelineStage : _selected;
            if (!(stage?.Phase is SkillTimelinePhaseDef timeline) || timeline.MobaLogicTimeline == null) return false;
            var boundSource = MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(timeline.MobaLogicTimeline));
            return string.Equals(source, boundSource, StringComparison.OrdinalIgnoreCase);
        }

        private void OnTimelineSourceExported(string source)
        {
            if (!IsInspectedTimelineSource(source)) return;
            _pendingTimelineExport = source;
            EditorApplication.delayCall -= RefreshSavedTimelineExport;
            EditorApplication.delayCall += RefreshSavedTimelineExport;
        }

        private void CancelTimelineExportRefresh()
        {
            EditorApplication.delayCall -= RefreshSavedTimelineExport;
            _pendingTimelineExport = null;
        }

        private void RefreshSavedTimelineExport()
        {
            var source = _pendingTimelineExport;
            _pendingTimelineExport = null;
            if (IsInspectedTimelineSource(source)) Run(ReloadTimelineExports);
        }

        private void ReloadTimelineExports()
        {
            _content.Refresh();
            if (!_preferFullPipeline && _mainTimelineStage != null) DrawMainTimeline();
            else DrawInspector();
            QueueFlowProgress();
            Repaint();
        }

        private void SelectInspectionTimeline(MobaSkillFlowCompositePreview preview, MobaSkillFlowStructure stage, string logicPath) =>
            preview.SelectTimeline(_skillId, _flowId,
                string.IsNullOrWhiteSpace(stage.Phase.PhaseId) ? stage.Path : stage.Phase.PhaseId, logicPath);

        private void AddTrackInspection(VisualElement card, MobaSkillFlowStructure stage, MobaSkillFlowCompositePreview preview,
            SkillTimelinePhaseDTO configured, SkillAssetDto presentation, string source, string presentationJson, bool compact)
        {
            var snapshot = MobaSkillFlowCompositePreview.Build(configured, triggerId => _content.Find(Triggers, triggerId), presentation);
            preview.Configure(snapshot, compact ? 0 : FindPreviewModel(_content, _skillId), _skillId,
                compact ? null : presentationJson, !compact && IsSkillCastPreviewSource(_skillId, source));
            var inspect = Panel(inset: true);
            inspect.name = "skillflow-track-details";
            card.Add(new IMGUIContainer(() => preview.Draw(
                items => DrawTrackSelection(inspect, snapshot, source, items, preview: preview, compact: compact, stage: stage), Repaint, compact))
                { name = compact ? "skillflow-stage-track-preview" : "skillflow-composite-preview" });
            card.Add(inspect);
            DrawTrackSelection(inspect, snapshot, source, Array.Empty<MobaSkillFlowCompositePreview.TrackItem>(), preview: preview, compact: compact);
        }

        internal void DrawTrackSelection(VisualElement panel, MobaSkillFlowCompositePreview.Snapshot snapshot, string source,
            MobaSkillFlowCompositePreview.TrackItem[] items, int selected = 0,
            MobaSkillFlowCompositePreview preview = null, bool compact = false, MobaSkillFlowStructure stage = null)
        {
            panel.Clear();
            if (items.Length == 0)
            {
                panel.Add(LabelText("点选演出、逻辑或位移片段，查看配置来源。"));
                return;
            }

            var item = items[selected];
            (preview ?? _compositePreview).Highlight(item);
            var detail = compact ? new VisualElement() : Row();
            var label = LabelText(TrackItemLabel(snapshot, item), bold: true);
            label.style.flexGrow = 1;
            detail.Add(label);
            switch (item.Kind)
            {
                case MobaSkillFlowCompositePreview.TrackKind.Presentation:
                    detail.Add(new Button(() => Run(() =>
                    {
                        if (stage == null) OpenTimelineSource(source);
                        else OpenBoundTimeline(stage, source, full: compact);
                    })) { text = "打开 ActionEditor", tooltip = source });
                    var id = snapshot.Presentation[item.Index].TemplateId;
                    if (id > 0)
                        detail.Add(new Button(() => Run(() => MobaPresentationTemplateInspector.OpenForTemplate(id)))
                            { text = "查看已发布特效模板", tooltip = $"特效模板 #{id}" });
                    break;
                case MobaSkillFlowCompositePreview.TrackKind.Motion:
                    var motion = snapshot.Motions[item.Index];
                    AddPointActions(motion.TriggerId, motion.StartMs);
                    break;
                case MobaSkillFlowCompositePreview.TrackKind.Logic:
                    var marker = snapshot.Markers[item.Index];
                    AddPointActions(marker.TriggerId, marker.AtMs);
                    break;
            }
            panel.Add(detail);

            if (items.Length > 1)
            {
                var overlap = compact ? new VisualElement() : Row();
                overlap.Add(LabelText("同一区域有多个片段："));
                for (var index = 0; index < items.Length; index++)
                {
                    var choice = index;
                    var button = new Button(() => DrawTrackSelection(panel, snapshot, source, items, choice, preview, compact, stage))
                        { text = TrackItemLabel(snapshot, items[index]) };
                    button.SetEnabled(index != selected);
                    overlap.Add(button);
                }
                panel.Add(overlap);
            }

            void AddPointActions(int triggerId, int atMs)
            {
                if (stage != null) detail.Add(new Button(() => Run(() => OpenBoundTimeline(stage, source, compact, triggerId, atMs, castAction: triggerId == 0)))
                    { text = "调整时机", tooltip = "在 ActionEditor 中定位此打点。" });
                if (triggerId <= 0) return;
                detail.Add(new Button(() => Run(() => MobaExplainWorkbenchTools.EditTrigger(triggerId)))
                    { text = "打开 Trigger", tooltip = $"Trigger #{triggerId}" });
            }
        }

        private static string TrackItemLabel(MobaSkillFlowCompositePreview.Snapshot snapshot, MobaSkillFlowCompositePreview.TrackItem item)
        {
            switch (item.Kind)
            {
                case MobaSkillFlowCompositePreview.TrackKind.Presentation:
                    var span = snapshot.Presentation[item.Index];
                    return $"{(span.Animation ? "动作" : "演出")} · {span.StartMs:0.##}–{span.EndMs:0.##} ms · {span.Label}";
                case MobaSkillFlowCompositePreview.TrackKind.Motion:
                    var motion = snapshot.Motions[item.Index];
                    return $"位移估算 · {motion.StartMs}–{motion.EndMs} ms · {motion.Description} · Trigger #{motion.TriggerId}";
                default:
                    var marker = snapshot.Markers[item.Index];
                    return $"逻辑打点 · {marker.AtMs} ms · {marker.Name} · Trigger #{marker.TriggerId}";
            }
        }

        internal static bool IsSkillCastPreviewSource(int skillId, string phaseSource) =>
            skillId > 0 && string.Equals(phaseSource, $"{MobaSkillFlowTimelineBinding.Folder}/skill_{skillId}.json", StringComparison.Ordinal);

        internal static int FindPreviewModel(MobaExplainPublishedContent content, int skillId)
        {
            if (skillId <= 0) return 0;
            var models = content.Rows(Heroes).Where(hero =>
                    Ids(hero, "SkillIds").Contains(skillId) || Ids(hero, "AdditionalSkillSlots").Contains(skillId) ||
                    content.Find(Luban + "attribute_templates", hero.Value<int>("AttributeTemplateId"))
                        ?.Value<int>("BasicAttackSkillId") == skillId)
                .Select(hero => hero.Value<int>("ModelId")).Distinct().Take(2).ToArray();
            return models.Length == 1 ? models[0] : 0;
        }

        internal static SerializedProperty InlineTimelineProperty(SerializedProperty phase)
        {
            if (!(phase?.managedReferenceValue is SkillTimelinePhaseDef timeline) || timeline.Timeline == null ||
                TimelineIsExternal(phase.FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline)))) return null;
            return phase.FindPropertyRelative(nameof(SkillTimelinePhaseDef.Timeline));
        }

        private SerializedProperty ResolveMainInlineTimeline(MobaSkillFlowStructure stage)
        {
            if (_preferFullPipeline || _showComparison || stage != _mainTimelineStage || _serialized == null) return null;
            _serialized.UpdateIfRequiredOrScript();
            var phase = _serialized.FindProperty(stage.Path);
            return ReferenceEquals(phase?.managedReferenceValue, stage.Phase) ? InlineTimelineProperty(phase) : null;
        }

        private void DrawInlineTimelineDuration(MobaSkillFlowStructure stage, InlineTimelineRuler ruler)
        {
            var duration = ResolveMainInlineTimeline(stage)?.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.DurationMs));
            if (duration == null) return;
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                var desired = EditorGUILayout.DelayedIntField("时长（ms）", duration.intValue);
                if (desired == duration.intValue) return;
                if (desired < 0) SetMessage("时长不能小于 0 ms。");
                else
                {
                    duration.intValue = desired;
                    ApplyInlineTimelineChanges(ruler);
                }
            }
        }

        private void ApplyInlineTimelineChanges(InlineTimelineRuler ruler)
        {
            if (!_serialized.ApplyModifiedProperties()) return;
            ruler.ScheduleRefresh();
            UpdateStatus();
        }

        private void DrawInlineTimelineEditor(MobaSkillFlowStructure stage, InlineTimelineRuler ruler)
        {
            var timeline = ResolveMainInlineTimeline(stage);
            if (timeline == null)
            {
                EditorGUILayout.HelpBox("内联时间轴不可编辑，请在阶段参数中检查配置或绑定。", MessageType.Info);
                return;
            }

            var events = timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.Events));
            var duration = timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.DurationMs));
            var recovery = timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.RecoveryStartMs)).intValue;
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                GUILayout.Label($"逻辑打点 · {events.arraySize} 条", EditorStyles.miniBoldLabel);
                var copyIndex = -1;
                var deleteIndex = -1;
                var retimeIndex = -1;
                var retimeValue = 0;
                var previousTime = int.MinValue;
                var unsorted = false;
                var outside = false;
                var maxTime = InlinePointLimit(duration.intValue, recovery);
                var sources = events.arraySize > 0 ? StageTriggerSources() : null;
                var catalogUnavailable = _content.Issues.Any(issue => issue.NavigateTo?.FilePath == PublishedPath(Triggers));
                for (var index = 0; index < events.arraySize; index++)
                {
                    var point = events.GetArrayElementAtIndex(index);
                    var time = InlinePointTime(point).intValue;
                    var effect = point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId)).intValue;
                    var tag = point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EventTag)).stringValue;
                    var entry = DescribeTrigger(_content, sources, effect, catalogUnavailable);
                    unsorted |= time < previousTime;
                    outside |= time < 0 || time > maxTime;
                    previousTime = time;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var changed = EditorGUILayout.DelayedIntField(time, GUILayout.Width(60));
                        GUILayout.Label("ms", EditorStyles.miniLabel, GUILayout.Width(19));
                        if (changed != time) (retimeIndex, retimeValue) = (index, changed);
                        using (new EditorGUI.DisabledScope(catalogUnavailable))
                        {
                            if (GUILayout.Button(new GUIContent(entry.Title, entry.Warning ?? tag ?? "更换 Trigger"),
                                    EditorStyles.miniButton, GUILayout.MinWidth(60), GUILayout.ExpandWidth(true)))
                                PickInlineTrigger(stage, index, GUILayoutUtility.GetLastRect(), ruler);
                        }
                        if (entry.Source != null && GUILayout.Button(new GUIContent("编辑规则", "直接打开此打点的 Trigger；不更换引用。"),
                                EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                            MobaExplainWorkbenchTools.EditTrigger(effect);
                        if (GUILayout.Button(new GUIContent("复制", "在同一时间复制，保留原规则及失败策略"), GUILayout.Width(42))) copyIndex = index;
                        if (GUILayout.Button(new GUIContent("−", "删除此打点，可撤销"), GUILayout.Width(24))) deleteIndex = index;
                    }
                    if (entry.Warning != null) GUILayout.Label(entry.Warning, EditorStyles.wordWrappedMiniLabel);
                }

                if (outside) EditorGUILayout.HelpBox($"有打点超出 0–{Math.Max(0, maxTime)} ms；修改时长不会移动已有打点。", MessageType.Warning);
                if (unsorted && GUILayout.Button("按时间整理打点（保留同刻顺序）")) SortInlinePoints(events);
                using (new EditorGUI.DisabledScope(catalogUnavailable || maxTime < 0))
                    if (GUILayout.Button("+ 选择 Trigger 添加打点")) PickInlineTrigger(stage, -1, GUILayoutUtility.GetLastRect(), ruler);

                if (retimeIndex >= 0 && !SetInlinePointTime(events, retimeIndex, retimeValue, maxTime))
                    SetMessage($"打点须在 0–{Math.Max(0, maxTime)} ms 内；启用恢复段时不能晚于恢复段起点。");
                if (copyIndex >= 0) CopyInlinePoint(events, copyIndex);
                if (deleteIndex >= 0) events.DeleteArrayElementAtIndex(deleteIndex);
                ApplyInlineTimelineChanges(ruler);
            }
        }

        private void PickInlineTrigger(MobaSkillFlowStructure stage, int index, Rect anchor, InlineTimelineRuler ruler)
        {
            var expected = ((SkillTimelinePhaseDef)stage.Phase).Timeline?.Events;
            var expectedPoint = index >= 0 && expected != null && index < expected.Length ? expected[index] : null;
            var expectedTime = expectedPoint?.AtMs;
            var expectedEffect = expectedPoint?.EffectId;
            ShowPublishedTriggerPicker(anchor, id =>
            {
                if (!CanEdit) return;
                var timeline = ResolveMainInlineTimeline(stage);
                var points = timeline?.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.Events));
                if (points == null || !ReferenceEquals(expected, ((SkillTimelinePhaseDef)stage.Phase).Timeline?.Events) || index >= points.arraySize) return;
                if (index >= 0)
                {
                    var point = points.GetArrayElementAtIndex(index);
                    var effect = point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId));
                    if (InlinePointTime(point).intValue != expectedTime || effect.intValue != expectedEffect) return;
                    effect.intValue = id;
                }
                else
                {
                    var maxTime = InlinePointLimit(timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.DurationMs)).intValue,
                        timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.RecoveryStartMs)).intValue);
                    if (maxTime < 0) return;
                    AddInlinePoint(points, id, maxTime);
                }
                ApplyInlineTimelineChanges(ruler);
                Repaint();
            }, IsInlineTriggerChoice);
        }

        internal static bool IsInlineTriggerChoice(JObject row)
        {
            var raw = (row["Scope"] ?? row["scope"])?.ToString();
            return raw == null || Enum.TryParse(raw, ignoreCase: true, out TriggerPlanScope scope) && scope == TriggerPlanScope.Global;
        }

        private static int InlinePointLimit(int duration, int recovery) => recovery < 0 ? duration : Math.Min(duration, recovery);

        private static SerializedProperty InlinePointTime(SerializedProperty point) => point.FindPropertyRelative(nameof(SkillTimelineEventDTO.AtMs));

        internal static bool SetInlinePointTime(SerializedProperty events, int index, int time, int maxTime)
        {
            if (time < 0 || time > maxTime) return false;
            InlinePointTime(events.GetArrayElementAtIndex(index)).intValue = time;
            SortInlinePoints(events);
            return true;
        }

        private static void SortInlinePoints(SerializedProperty events)
        {
            for (var index = 1; index < events.arraySize; index++)
            {
                var time = InlinePointTime(events.GetArrayElementAtIndex(index)).intValue;
                var destination = index;
                while (destination > 0 && InlinePointTime(events.GetArrayElementAtIndex(destination - 1)).intValue > time) destination--;
                if (destination != index) events.MoveArrayElement(index, destination);
            }
        }

        internal static void AddInlinePoint(SerializedProperty events, int id, int maxTime)
        {
            var time = 0;
            var destination = 0;
            for (var index = 0; index < events.arraySize; index++)
            {
                var candidate = InlinePointTime(events.GetArrayElementAtIndex(index)).intValue;
                if (candidate < time || candidate > maxTime) continue;
                (time, destination) = (candidate, index + 1);
            }
            events.InsertArrayElementAtIndex(destination);
            WriteInlinePoint(events.GetArrayElementAtIndex(destination), time, id, (int)EffectExecuteMode.InternalOnly, false, "");
        }

        internal static void CopyInlinePoint(SerializedProperty events, int index)
        {
            var source = events.GetArrayElementAtIndex(index);
            var time = InlinePointTime(source).intValue;
            var effect = source.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId)).intValue;
            var mode = source.FindPropertyRelative(nameof(SkillTimelineEventDTO.ExecuteMode)).intValue;
            var abort = source.FindPropertyRelative(nameof(SkillTimelineEventDTO.AbortOnFailure)).boolValue;
            var tag = source.FindPropertyRelative(nameof(SkillTimelineEventDTO.EventTag)).stringValue;
            events.InsertArrayElementAtIndex(index + 1);
            WriteInlinePoint(events.GetArrayElementAtIndex(index + 1), time, effect, mode, abort, tag);
        }

        private static void WriteInlinePoint(SerializedProperty point, int time, int effect, int mode, bool abort, string tag)
        {
            InlinePointTime(point).intValue = time;
            point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId)).intValue = effect;
            point.FindPropertyRelative(nameof(SkillTimelineEventDTO.ExecuteMode)).intValue = mode;
            point.FindPropertyRelative(nameof(SkillTimelineEventDTO.AbortOnFailure)).boolValue = abort;
            point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EventTag)).stringValue = tag;
        }

        private void DrawBoundStageTimeline(VisualElement card, MobaSkillFlowStructure stage)
        {
            card.Clear();
            SelectedStagePreview.Suspend();
            card.Add(Heading("阶段片段", 14));
            var logic = StageBinding(stage)?.objectReferenceValue as TextAsset;
            var logicPath = logic == null ? null : AssetDatabase.GetAssetPath(logic);
            SelectInspectionTimeline(SelectedStagePreview, stage, logicPath);
            if (string.IsNullOrEmpty(logicPath))
            {
                card.Add(new HelpBox("找不到绑定的逻辑导出，请在右侧重新绑定。", HelpBoxMessageType.Warning));
                return;
            }

            var source = MobaSkillFlowTimelineBinding.SourcePathForLogic(logicPath);
            var hasSource = source != null && File.Exists(Absolute(source));
            var sourceLabel = LabelText(hasSource ? Path.GetFileName(source) : Path.GetFileName(logicPath));
            sourceLabel.tooltip = hasSource ? source : logicPath;
            card.Add(sourceLabel);
            var actions = Row();
            actions.style.flexWrap = Wrap.Wrap;
            if (hasSource)
                actions.Add(new Button(() => Run(() => OpenBoundTimeline(stage, source, full: true)))
                    { name = "skillflow-open-actioneditor", text = "打开 ActionEditor", tooltip = source });
            actions.Add(new Button(() => Run(() => { if (ReferenceEquals(_selected, stage)) ReloadTimelineExports(); }))
                { name = "skillflow-stage-reload-export", text = "重新检查导出", tooltip = "重读磁盘导出，保留本阶段检查帧；不保存或发布。" });
            card.Add(actions);

            SkillTimelinePhaseDTO configured = null;
            if (hasSource)
            {
                card.Add(LabelText(DescribeTimelineSource(source)));
                try
                {
                    configured = MobaSkillFlowTimelineBinding.ReadExport(Absolute(source), out var presentation, out _);
                    card.Add(LabelText($"磁盘配对导出 · {configured.DurationMs} ms · 非战斗实演"));
                    card.Add(LabelText("蓝：动作 · 紫：特效 · 位移按已发布 Trigger 估算。"));
                    AddTrackInspection(card, stage, SelectedStagePreview, configured, presentation, source, null, compact: true);
                }
                catch (Exception error)
                {
                    card.Add(new HelpBox("无法读取有效的双通道导出：" + error.Message, HelpBoxMessageType.Warning));
                }
            }
            else card.Add(new HelpBox("找不到配对的 ActionEditor 作者源。", HelpBoxMessageType.Warning));

            if (configured != null)
            {
                var points = new Foldout { text = "逻辑打点与 HFSM 证据", value = false };
                DrawTimelinePoints(points, configured, stage, source, full: true);
                points.Add(new IMGUIContainer(() => DrawTimelineHfsmRequests(configured, "当前磁盘逻辑导出")));
                card.Add(points);
                return;
            }

            try
            {
                card.Add(LabelText("仅查看磁盘上的逻辑导出，未通过配对检查。"));
                var logical = MobaActionTimelineCompiler.CompileLogicPhase(File.ReadAllText(Absolute(logicPath)));
                DrawTimelinePoints(card, logical);
                card.Add(new IMGUIContainer(() => DrawTimelineHfsmRequests(logical, "当前磁盘逻辑导出")));
            }
            catch (Exception error)
            {
                card.Add(new HelpBox("无法读取逻辑导出：" + error.Message, HelpBoxMessageType.Warning));
            }
        }

        private void DrawTimelinePoints(VisualElement card, SkillTimelinePhaseDTO configured,
            MobaSkillFlowStructure stage = null, string source = null, bool full = false)
        {
            var points = (configured.Events ?? Array.Empty<SkillTimelineEventDTO>()).Where(point => point != null)
                .OrderBy(point => point.AtMs).ToArray();
            card.Add(Heading($"{configured.DurationMs} ms · {points.Length} 个逻辑打点", 13));
            card.Add(LabelText("以下是时间轴内的配置时间，不是战斗回放帧。"));
            if (stage != null && FindTimelineHfsmRequests(configured, _content).Length == 0)
                card.Add(LabelText("阶段内没有显式 HFSM 请求打点；预览中的施法动作是参考姿态，不代表状态切换时机。"));
            if (points.Length == 0) return;
            if (configured.DurationMs > 0)
            {
                var ruler = Row();
                ruler.style.height = 12;
                ruler.style.marginTop = 4;
                ruler.style.marginBottom = 5;
                ruler.style.backgroundColor = InsetColor;
                foreach (var group in points.Where(point => point.AtMs >= 0 && point.AtMs <= configured.DurationMs).GroupBy(point => point.AtMs))
                    ruler.Add(new VisualElement { tooltip = $"{group.Key} ms · {group.Count()} 个打点", style =
                        { position = Position.Absolute, left = Length.Percent(100f * group.Key / configured.DurationMs), marginLeft = -2,
                            width = 4, top = 0, bottom = 0, backgroundColor = StageAccent(SkillPhaseType.Timeline) } });
                card.Add(ruler);
            }

            const int visiblePoints = 6;
            foreach (var point in points.Take(visiblePoints)) card.Add(PointLabel(point));
            if (points.Length <= visiblePoints) return;
            var rest = new Foldout { text = $"还有 {points.Length - visiblePoints} 个打点", value = false };
            foreach (var point in points.Skip(visiblePoints)) rest.Add(PointLabel(point));
            card.Add(rest);

            VisualElement PointLabel(SkillTimelineEventDTO point)
            {
                var trigger = _content.Find(Triggers, point.EffectId);
                var label = LabelText(point.RequestCastAction ? $"{point.AtMs} ms · HFSM 请求施法动作"
                    : MobaSkillFlowTimelineBinding.DescribeEffectPoint(point.EffectId, point.AtMs, trigger));
                label.tooltip = point.EventTag;
                if (stage == null) return label;
                var row = Row();
                row.style.flexWrap = Wrap.Wrap;
                label.style.flexGrow = 1;
                row.Add(label);
                row.Add(new Button(() => Run(() => OpenBoundTimeline(stage, source, full, point.EffectId, point.AtMs, point.RequestCastAction)))
                    { text = "调整时机", tooltip = "在 ActionEditor 中定位此打点。" });
                return row;
            }
        }

        private void DrawMainTimelinePresentation(VisualElement card, string logicPath)
        {
            var source = $"{MobaSkillFlowTimelineBinding.Folder}/skill_{_skillId}.json";
            var presentation = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.PresentationSuffix);
            if (!File.Exists(Absolute(presentation)))
            {
                card.Add(LabelText("未找到本技能按技能 ID 加载的演出时间轴导出；这不代表技能没有其他表现。"));
                return;
            }

            var sameSource = string.Equals(logicPath,
                MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.LogicSuffix), StringComparison.Ordinal);
            if (sameSource) card.Add(LabelText("技能级演出与阶段逻辑来自同一时间轴源；实际播放请以战斗预览为准。"));
            else
            {
                card.Add(new HelpBox("本技能的演出时间轴独立于当前阶段的逻辑来源。ActionEditor 中看到的阶段源不一定是战斗中播放的动作。",
                    HelpBoxMessageType.Info));
                if (File.Exists(Absolute(source)))
                    card.Add(new Button(() => Run(() => OpenTimelineSource(source))) { text = "打开技能演出源 · ActionEditor" });
            }
        }

        internal static SkillTimelineEventDTO[] FindTimelineHfsmRequests(SkillTimelinePhaseDTO timeline, MobaExplainPublishedContent content) =>
            (timeline?.Events ?? Array.Empty<SkillTimelineEventDTO>())
            .Where(point => point != null && (point.RequestCastAction || point.EffectId > 0 &&
                MobaSkillFlowTimelineBinding.ContainsHfsmRequest(content.Find(Triggers, point.EffectId))))
            .OrderBy(point => point.AtMs).ToArray();

        private void DrawTimelineHfsmRequests(SkillTimelinePhaseDTO timeline, string source)
        {
            if (timeline == null) return;
            var requests = FindTimelineHfsmRequests(timeline, _content);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("HFSM 动作 · 请求与实演", EditorStyles.boldLabel);
                var summary = requests.Length == 0
                    ? $"{source}未找到直接引用 HFSM 参数动作的已发布规则。技能仍可能由 HFSM 进入施法动作。"
                    : $"{source} · 阶段内时间；Trigger 写参数，实际状态和动作由 HFSM 决定。";
                GUILayout.Label(summary, EditorStyles.wordWrappedMiniLabel);
                foreach (var point in requests)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(point.RequestCastAction ? $"{point.AtMs} ms · HFSM 请求施法动作" :
                            $"{point.AtMs} ms · HFSM 请求 · Trigger #{point.EffectId}", EditorStyles.wordWrappedMiniLabel);
                        if (GUILayout.Button("编辑规则", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                            MobaExplainWorkbenchTools.EditTrigger(point.EffectId);
                    }
                }
                if (Skill != null && GUILayout.Button(new GUIContent("实演 HFSM 动作（已发布）",
                        "打开当前技能的战斗预览并展开 HFSM 证据；不会读取或发布当前草稿。")))
                    MobaSkillPreviewWindow.OpenSkill(_skillId, passive: false, title: $"#{_skillId} {Skill["Name"]}",
                        refresh: true, showHfsmEvidence: true);
            }
        }

        private void DrawMainTimelinePlaytest()
        {
            var playtest = Panel(inset: true);
            playtest.style.marginTop = 8;
            playtest.Add(Heading("战斗试打", 14));
            playtest.Add(LabelText("用同一个用例看实际命中、伤害和对象生成。试跑取当前 Flow 与已落盘的逻辑导出；已发布预览取发布版。两者都不读取 ActionEditor 内存修改。"));
            var actions = Row();
            var draft = new Button(() => Run(CompareDraft)) { text = "试跑当前 Flow" };
            draft.SetEnabled(CanEdit);
            actions.Add(draft);
            actions.Add(new Button(() => Run(RefreshPreview)) { text = "刷新已发布预览", tooltip = "使用已发布 Flow，不读取 Flow 草稿。" });
            playtest.Add(actions);
            _mainTimeline.Add(playtest);
        }
    }
}

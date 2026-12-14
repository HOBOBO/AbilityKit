using System;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Editor;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Triggering.Runtime.Plan.Json;
using UnityEditor;
using UnityEngine.UIElements;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        private ScrollView _comparison;
        private bool _showComparison;
        private string _diagnosticStagePath;

        private void ShowComparison(bool show)
        {
            _showComparison = show;
            ApplyComparisonVisibility();
            if (show) DrawComparison(validate: false);
        }

        private void ApplyComparisonVisibility()
        {
            if (_comparison == null) return;
            var showMain = !_showComparison && !_preferFullPipeline && _mainTimelineStage != null;
            _comparison.style.display = _showComparison ? DisplayStyle.Flex : DisplayStyle.None;
            _stageSplit.style.display = _showComparison || showMain ? DisplayStyle.None : DisplayStyle.Flex;
            _mainTimeline.style.display = showMain ? DisplayStyle.Flex : DisplayStyle.None;
            _mainTimelineTab.style.display = _mainTimelineStage == null ? DisplayStyle.None : DisplayStyle.Flex;
            MobaWorkbenchStyle.SetSelected(_mainTimelineTab, showMain);
            MobaWorkbenchStyle.SetSelected(_editTab, !_showComparison && !showMain);
            MobaWorkbenchStyle.SetSelected(_comparisonTab, _showComparison);
            UpdateStageNavigation();
            if (showMain) DrawMainTimeline();
            else if (_mainTimelineStage != null) _compositePreview.Suspend();
            else _compositePreview.Dispose();
        }

        private void UpdateFlowProgress()
        {
            if (_flowProgress == null || !_showComparison) return;
            var skill = Skill;
            var preCastId = skill?.Value<int>("PreCastFlowId") ?? 0;
            var castId = skill?.Value<int>("CastFlowId") ?? 0;
            _flowProgress.style.display = preCastId > 0 || castId > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (preCastId <= 0 && castId <= 0) return;

            var authored = ReadRevision(id =>
            {
                var flow = _asset?.dataList?.SingleOrDefault(item => item?.Id == id);
                return flow == null ? null : new SkillFlowMO(MobaSkillPipelineExporter.CompileFlow(flow));
            });
            var published = _content.Issues.Any(issue => issue.NavigateTo?.FilePath == PublishedPath(Flows)) ? null : ReadRevision(id =>
            {
                var row = _content.Find(Flows, id);
                return row == null ? null : new SkillFlowMO(row.ToObject<SkillFlowDTO>());
            });
            var current = MobaSkillPreviewWindow.CurrentObservation;
            var matching = current != null && current.SkillId == _skillId && !current.Passive ? current : null;
            _flowProgress.text = MobaSkillFlowRevision.DescribeProgress(authored, published, matching?.Capture.FlowRevision, _lastDirty);
            if (matching != null) _flowProgress.text += $"\n当前用例：{matching.Case.Label} · 独立校验：{matching.Acceptance.Status}";

            string ReadRevision(Func<int, SkillFlowMO> resolve)
            {
                try { return MobaSkillFlowRevision.Compute(_skillId, preCastId, castId, resolve); }
                catch (Exception) { return null; }
            }
        }

        private void DrawComparison(bool validate)
        {
            if (validate) RequireEdit();
            _comparison.Clear();
            var actions = Row();
            actions.Add(new Button(() => Run(() => { _content.Refresh(); DrawComparison(false); QueueFlowProgress(); })) { text = "刷新对比" });
            var validateButton = new Button(() => Run(() => DrawComparison(true))) { text = "校验当前技能的 Flow" };
            validateButton.SetEnabled(CanEdit && Skill != null);
            actions.Add(validateButton);
            var preview = new Button(() => MobaSkillPreviewWindow.OpenSkill(_skillId, passive: false, title: $"#{_skillId} {Skill?["Name"]}"))
                { text = "返回战斗预览" };
            preview.SetEnabled(Skill != null);
            actions.Add(preview);
            _comparison.Add(actions);
            var skill = Skill;
            if (skill == null)
            {
                _comparison.Add(new HelpBox("请先选择一个已发布的主动技能。", HelpBoxMessageType.Info));
                return;
            }

            _comparison.Add(Heading("当前作者数据 ↔ 已发布 Unity Flow", 14));
            var progress = Panel(inset: true);
            progress.Add(_flowProgress);
            if (DefaultFlow(skill) > 0) _comparison.Add(progress);
            UpdateFlowProgress();
            _comparison.Add(new HelpBox("实演预览使用已发布 Flow 与配置，以及当前磁盘上的资源；不读取 Flow 草稿。发布仍需手动确认。",
                HelpBoxMessageType.Info));
            if (validate) _comparison.Add(LabelText("定向校验使用当前 Flow 与已发布依赖，不替代发布前的全量源校验和运行时引用检查。"));

            var before = skill.Value<int>("PreCastFlowId");
            var cast = skill.Value<int>("CastFlowId");
            (MobaConfigDatabase Config, TriggerPlanJsonDatabase Triggers) inputs = default;
            if (validate && (before > 0 || cast > 0))
            {
                try { inputs = MobaExplainWorkbenchTools.ReadPublishedValidationInputs(); }
                catch (Exception error)
                {
                    _comparison.Add(new HelpBox("无法读取已发布依赖，跳过定向引用检查：" + error.Message, HelpBoxMessageType.Error));
                }
            }
            if (before > 0 && before == cast) DrawComparedFlow("预施法 / 施法", before, validate, inputs.Config, inputs.Triggers);
            else
            {
                DrawComparedFlow("预施法", before, validate, inputs.Config, inputs.Triggers);
                DrawComparedFlow("施法", cast, validate, inputs.Config, inputs.Triggers);
            }
        }

        private void DrawComparedFlow(string role, int flowId, bool validate, MobaConfigDatabase config, TriggerPlanJsonDatabase triggers)
        {
            if (flowId <= 0)
            {
                _comparison.Add(LabelText(role + " · 未绑定"));
                return;
            }

            var section = new Foldout { text = $"{role} · Flow #{flowId}", value = true };
            _comparison.Add(section);
            var owners = Consumers(_content.Rows(Skills), flowId).Where(skill => skill.Value<int>("Id") != _skillId)
                .OrderBy(skill => skill.Value<int>("Id")).ToArray();
            if (owners.Length > 0) section.Add(LabelText("还被这些技能共享：" + string.Join("、", owners.Select(skill => $"#{skill["Id"]} {skill["Name"]}"))));
            var flows = _asset?.dataList ?? Array.Empty<SkillFlowDef>();
            var indexes = Enumerable.Range(0, flows.Length).Where(index => flows[index]?.Id == flowId).ToArray();
            if (indexes.Length != 1)
            {
                section.Add(new HelpBox(indexes.Length == 0 ? "作者资产缺少该 Flow。" : "作者资产中该 Flow ID 重复。", HelpBoxMessageType.Error));
                return;
            }
            var authorIndex = indexes[0];
            var authored = flows[authorIndex];
            var pairedErrors = 0;
            foreach (var stage in MobaSkillFlowStructure.Read(authored, authorIndex).SelectMany(root => root.Flatten()))
            {
                if (!(stage.Phase is SkillTimelinePhaseDef timeline) || timeline.MobaLogicTimeline == null) continue;
                var logic = AssetDatabase.GetAssetPath(timeline.MobaLogicTimeline);
                var source = logic.EndsWith(MobaSkillFlowTimelineBinding.LogicSuffix, StringComparison.Ordinal)
                    ? MobaSkillFlowTimelineBinding.PairedPath(logic, ".json") : null;
                var binding = LabelText($"{stage.Phase.DisplayTitle} · {logic}");
                binding.tooltip = source;
                section.Add(binding);
                if (!validate) continue;
                try
                {
                    if (source == null) throw new InvalidDataException("阶段未绑定到 MOBA 逻辑导出。");
                    MobaSkillFlowTimelineBinding.ReadExport(Absolute(source));
                }
                catch (Exception error)
                {
                    pairedErrors++;
                    AddDiagnostic(section, flowId, stage.Path, error.Message, HelpBoxMessageType.Error,
                        source != null && File.Exists(Absolute(source)) ? source : null);
                }
            }

            var baselineIssue = _content.Issues.FirstOrDefault(issue => issue.NavigateTo?.FilePath == PublishedPath(Flows));
            if (baselineIssue != null) section.Add(new HelpBox("发布 Flow 基线不可读，无法对比。", HelpBoxMessageType.Warning));
            try
            {
                var current = MobaSkillPipelineExporter.CompileFlow(authored);
                if (baselineIssue == null) DrawFlowChanges(section, current, _content.Find(Flows, flowId)?.ToObject<SkillFlowDTO>(), authorIndex);
                if (!validate || config == null) return;
                var report = new MobaRuntimeValidationReport();
                var stages = MobaSkillFlowComparison.Stages(current, authorIndex).ToArray();
                MobaBattleConfigReferenceValidator.ValidateSkillFlow(config, triggers, report, new SkillFlowMO(current), "flow", _skillId);
                section.Add(LabelText($"定向校验：{report.ErrorCount + pairedErrors} 个错误，{report.WarningCount} 个警告"));
                foreach (var issue in report.Entries)
                {
                    var path = issue.Path.StartsWith("flow.", StringComparison.Ordinal) ? issue.Path.Substring("flow.".Length) : issue.Path;
                    var stage = MobaSkillFlowComparison.FindDiagnosticStage(stages, path);
                    var triggerId = MobaSkillFlowComparison.FindDiagnosticTrigger(current, path);
                    AddDiagnostic(section, flowId, stage?.AuthorPath, $"{path}：{issue.Message}",
                        issue.Severity == MobaRuntimeValidationSeverity.Error ? HelpBoxMessageType.Error : HelpBoxMessageType.Warning,
                        triggerId: triggerId);
                }
            }
            catch (Exception error)
            {
                section.Add(new HelpBox("无法完成 Flow 对比或校验：" + error.Message, HelpBoxMessageType.Error));
                section.Add(new Button(() => JumpToDiagnostic(flowId, null)) { text = "打开该 Flow" });
            }
        }

        private void DrawFlowChanges(VisualElement section, SkillFlowDTO current, SkillFlowDTO published, int authorIndex)
        {
            if (MobaSkillFlowComparison.SameFlow(current, published))
            {
                section.Add(LabelText("当前 Flow 发布字段与已发布版一致。"));
                return;
            }

            section.Add(LabelText(published == null ? "该 Flow 尚未发布。" : EditorUtility.IsDirty(_asset)
                ? "当前稿与已发布版不同；SkillFlowCO 有未保存修改。"
                : "已保存，当前编译结果尚未发布。", bold: true));
            if (published != null && !MobaSkillFlowComparison.SameFlowFields(current, published)) section.Add(LabelText("Flow 级参数已变更。"));
            foreach (var change in MobaSkillFlowComparison.Changes(current, published, authorIndex))
            {
                var stage = change.Current ?? change.Published;
                section.Add(LabelText($"{stage.Title} · {change.Detail}"));
                if (change.Current != null)
                    section.Add(new Button(() => JumpToDiagnostic(current.Id, stage.AuthorPath)) { text = "定位阶段" });
            }
        }

        private void AddDiagnostic(VisualElement section, int flowId, string stagePath, string message,
            HelpBoxMessageType severity, string timelineSource = null, int triggerId = 0)
        {
            section.Add(new HelpBox(message, severity));
            var links = Row();
            links.Add(new Button(() => JumpToDiagnostic(flowId, stagePath)) { text = stagePath == null ? "打开 Flow" : "定位阶段" });
            if (timelineSource != null) links.Add(new Button(() => OpenTimelineSource(timelineSource)) { text = "打开 ActionEditor" });
            if (triggerId > 0) links.Add(new Button(() => MobaExplainWorkbenchTools.Navigate(MobaExplainWorkbenchTools.TriggerEditorRoute(triggerId)))
                { text = $"定位 Trigger #{triggerId}" });
            section.Add(links);
        }

        private void JumpToDiagnostic(int flowId, string stagePath)
        {
            _showComparison = false;
            _diagnosticStagePath = stagePath;
            SelectFlow(flowId);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AbilityKit.Ability.Explain;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Scenario;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        private void OpenProjectileTemplate()
        {
            RequireEdit();
            var flow = _flow;
            var skillId = _skillId;
            if (flow == null || Skill?.Value<int>("CastFlowId") != flow.Id)
                throw new InvalidOperationException("请先切换到技能的施法 Flow。");

            var dialog = CreateInstance<MobaProjectileDraftWindow>();
            dialog.Configure(skillId, flow.Id, phase =>
            {
                RequireEdit();
                if (!ReferenceEquals(flow, _flow) || _skillId != skillId)
                    throw new InvalidOperationException("技能或 Flow 已切换，请重新打开模板。");
                if (Skill?.Value<int>("PreCastFlowId") == flow.Id ||
                    Consumers(_content.Rows(MobaExplainPublishedContent.Skills), flow.Id).Any(row => row.Value<int>("Id") != skillId))
                    throw new InvalidOperationException("此 Flow 被其他技能或预施法共享。模板不会修改共享 Flow；请在普通阶段编辑中处理。");
                var draft = flow.PreviewAppend(phase);
                var compiled = MobaSkillPipelineExporter.CompileFlow(draft);
                var (configs, triggers) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
                var report = new MobaRuntimeValidationReport();
                MobaBattleConfigReferenceValidator.ValidateSkillFlow(configs, triggers, report, new SkillFlowMO(compiled), "flow", skillId);
                if (report.ErrorCount > 0) throw new InvalidOperationException(string.Join("\n", report.Entries
                    .Where(entry => entry.Severity == MobaRuntimeValidationSeverity.Error).Select(entry => $"{entry.Path}：{entry.Message}")));
                if (!EditorUtility.DisplayDialog("追加发射阶段", $"在 Flow #{flow.Id} 末尾新增一个 ActionEditor 时间轴阶段。" +
                    "不会替换已有阶段；确认现有流程不会重复发射。", "追加草稿", "取消")) return null;
                if (!AddWorkbenchPhase(flow, null, phase, openCreatedTimeline: false)) return null;
                var phaseId = phase.PhaseId;
                var logic = phase.MobaLogicTimeline;
                var triggerId = phase.Timeline.Events.Single().EffectId;
                SetMessage("已追加投射物发射阶段，可撤销；未保存或发布。请用命中、落空用例确认实际行为。");
                return () => OpenProjectileTimeline(skillId, flow.Id, phaseId, logic, triggerId);
            });
            dialog.titleContent = new GUIContent("定向投射物制作模板");
            dialog.minSize = new Vector2(455, 505);
            dialog.ShowUtility();
        }

        private void OpenProjectileTimeline(int skillId, int flowId, string phaseId, TextAsset originalLogic, int triggerId)
        {
            RequireEdit();
            if (_skillId != skillId || _flowId != flowId)
                throw new InvalidOperationException("请切回创建草稿时的技能和 Flow，再打开发射阶段。");
            var index = Array.FindIndex(_asset.dataList, flow => flow?.Id == flowId);
            var stage = index < 0 ? null : FindTimelineReturnStage(
                MobaSkillFlowStructure.Read(_asset.dataList[index], index).SelectMany(item => item.Flatten()), null, phaseId);
            if (!(stage?.Phase is SkillTimelinePhaseDef timeline) || originalLogic == null || timeline.MobaLogicTimeline != originalLogic)
                throw new InvalidOperationException("发射阶段已撤销、删除或改绑，请从当前技能管线选择阶段。");
            var source = MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(originalLogic));
            if (source == null) throw new InvalidDataException("找不到此发射阶段绑定的时间轴源。");
            var full = _preferFullPipeline || !ReferenceEquals(_mainTimelineStage?.Phase, timeline);
            _preferFullPipeline = full;
            _showComparison = false;
            SelectNewPhase(timeline);
            OpenBoundTimeline(stage, source, full, effectId: triggerId, followEffectOnReturn: true);
            if (!IsOpenTimelineSource(source)) throw new InvalidOperationException("未切换到发射时间轴。请先处理 ActionEditor 当前源的修改，再重试。");
        }
    }

    /// <summary>
    /// 为已有发射规则准备时间轴阶段和一对独立验收草稿；不创建技能、Trigger、投射物资产或发布 Flow。
    /// </summary>
    internal sealed class MobaProjectileDraftWindow : OdinEditorWindow
    {
        [ShowInInspector, BoxGroup("当前技能"), HideLabel, DisplayAsString]
        private string _context;
        private int _triggerId;
        private MobaProjectileDraft.RuleChoice[] _rules = Array.Empty<MobaProjectileDraft.RuleChoice>();
        private string _ruleCatalogError;
        private readonly AdvancedDropdownState _triggerPickerState = new AdvancedDropdownState();
        [BoxGroup("1 · 发射阶段"), LabelText("阶段时长 (ms)"), MinValue(MobaSkillFlowTimelineBinding.MinimumDurationMs), SerializeField]
        private int _duration = 800;
        [BoxGroup("1 · 发射阶段"), LabelText("发射打点 (ms)"), MinValue(0), SerializeField]
        private int _release = 250;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("引用 .battlescene"), Sirenix.OdinInspector.FilePath(Extensions = "battlescene", AbsolutePath = true), SerializeField]
        private string _scene = "";
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("施法者别名"), SerializeField]
        private string _caster = "caster";
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("实际技能槽号"), MinValue(1), SerializeField]
        private int _slot = 1;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("DamageApply 配置 ID"), MinValue(1), SerializeField]
        private int _damageId;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("命中方向（世界坐标）"), SerializeField]
        private Vector3 _hit = Vector3.forward;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("落空方向（世界坐标）"), SerializeField]
        private Vector3 _miss = Vector3.right;
        [ShowInInspector, HideLabel, DisplayAsString(false)]
        private string _status = "模板只引用已发布规则，不创建规则或发布 Flow。验收方向请按场景站位调整。";
        private Func<SkillTimelinePhaseDef, Action> _append;
        private Action _openTimeline;
        private int _skillId;

        internal void Configure(int skillId, int flowId, Func<SkillTimelinePhaseDef, Action> append)
        {
            _skillId = skillId;
            _context = $"技能 #{skillId} · 施法 Flow #{flowId} · 仅创建草稿";
            _append = append;
            RefreshPublishedRules(import: false);
        }

        private MobaProjectileDraft.RuleChoice SelectedRule => _rules.FirstOrDefault(rule => rule.Id == _triggerId);

        [BoxGroup("1 · 发射阶段"), PropertyOrder(-1), OnInspectorGUI]
        private void DrawTriggerPicker()
        {
            var selected = SelectedRule;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!HasAppend || _rules.Length == 0))
                {
                    var label = selected == null ? "选择已发布 Trigger…" : selected.Title;
                    if (GUILayout.Button(new GUIContent(label, label), EditorStyles.popup))
                    {
                        var entries = _rules.Select(rule => new MobaBattleScenarioConfigEntry(rule.Id,
                            $"{rule.Name} · {rule.ShortActions}", MobaBattleScenarioConfigKind.Effect, rule.Group)).ToArray();
                        new MobaBattleScenarioConfigDropdown(_triggerPickerState, "发射阶段 · 已发布规则", entries, entry =>
                        {
                            if (!HasAppend) return;
                            _triggerId = entry.Id;
                            Repaint();
                        }).Show(GUILayoutUtility.GetLastRect());
                    }
                }
                if (GUILayout.Button("刷新发布列表", GUILayout.ExpandWidth(false))) RefreshPublishedRules(import: true);
            }
            if (_ruleCatalogError != null)
                EditorGUILayout.HelpBox($"无法读取已发布规则：{_ruleCatalogError}", MessageType.Warning);
            else if (selected == null)
                EditorGUILayout.HelpBox(_triggerId > 0 ? $"发布列表中已找不到 Trigger #{_triggerId}，请重新选择。"
                    : "按名称、编号或动作搜索。优先查看「包含发射投射物」分组。", MessageType.Info);
            else
            {
                EditorGUILayout.LabelField($"已发布动作：{selected.Actions}", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(selected.HasShot ? "规则声明了发射动作；是否执行仍取决于规则条件与分支。"
                    : "未发现直接发射动作；可能是间接调用，请先核对规则。", EditorStyles.wordWrappedMiniLabel);
                if (selected.CanEdit)
                {
                    if (GUILayout.Button("编辑所选 Trigger…", EditorStyles.miniButton)) MobaExplainWorkbenchTools.EditTrigger(selected.Id);
                }
                else if (GUILayout.Button("查看已发布规则 JSON", EditorStyles.miniButton))
                    MobaExplainWorkbenchTools.Navigate(NavigationTarget.OpenFile(selected.PublishedPath));
            }
        }

        private void RefreshPublishedRules(bool import)
        {
            try
            {
                if (import) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                _rules = MobaProjectileDraft.ReadPublishedRules();
                _ruleCatalogError = _rules.Length == 0 ? "没有可选择的已发布规则。请检查 Trigger 发布。" : null;
            }
            catch (Exception error)
            {
                _rules = Array.Empty<MobaProjectileDraft.RuleChoice>();
                _ruleCatalogError = error.Message;
            }
        }

        [BoxGroup("1 · 发射阶段"), Button("追加草稿并打开 ActionEditor"), ShowIf(nameof(HasAppend)), EnableIf(nameof(CanAppend))]
        private void AppendPhase() => Run(() =>
        {
            var open = _append?.Invoke(MobaProjectileDraft.BuildPhase(_triggerId, _duration, _release));
            if (open == null) return;
            _openTimeline = open;
            _append = null;
            OpenCreatedTimeline();
        });

        private bool HasAppend => _append != null;
        private bool HasCreatedTimeline => _openTimeline != null;
        private bool CanAppend => HasAppend && SelectedRule != null && !EditorApplication.isPlayingOrWillChangePlaymode;

        [BoxGroup("1 · 发射阶段"), Button("打开已追加的发射时间轴"), ShowIf(nameof(HasCreatedTimeline))]
        private void OpenCreatedTimeline()
        {
            try
            {
                _openTimeline?.Invoke();
                _status = "阶段已追加。请在 ActionEditor 调整发射打点，再点「保存并回预览」。Flow 尚未保存或发布。";
            }
            catch (Exception error)
            {
                _status = $"阶段已追加，但未打开 ActionEditor：{error.Message}";
            }
        }

        [BoxGroup("2 · 命中 / 落空验收"), HorizontalGroup("2 · 命中 / 落空验收/用例"), Button("打开命中用例草稿")]
        private void OpenHit() => Run(() => OpenCase(true));

        [BoxGroup("2 · 命中 / 落空验收"), HorizontalGroup("2 · 命中 / 落空验收/用例"), Button("打开落空用例草稿")]
        private void OpenMiss() => Run(() => OpenCase(false));

        private void OpenCase(bool hit)
        {
            if (_skillId <= 0 || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在 Edit Mode 从技能管线打开模板。");
            if (!File.Exists(_scene) || !string.Equals(Path.GetExtension(_scene), ".battlescene", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择已保存的 .battlescene 文件。");
            var scene = Path.GetFullPath(_scene);
            var title = $"技能 #{_skillId} · 投射物{(hit ? "命中" : "落空")}";
            var dsl = MobaProjectileDraft.BuildCaseDsl(_skillId, _caster, _slot, _damageId, _hit, _miss, hit);
            var template = new BattleScenarioAcceptanceTemplate(title, Path.GetFileName(scene), "只输入一次方向施法",
                hit ? "出现该技能的施法及指定伤害事件" : "出现该技能的施法，不出现指定伤害事件", () => scene, dsl);
            if (!EditorUtility.DisplayDialog("在 Battle Scenario 打开草稿", "将切换当前用例。请先保存上一份修改；也可以在用例编辑器撤销本次切换。", "打开草稿", "取消")) return;
            var window = GetWindow<BattleScenarioWindow>("战斗测试用例编辑器");
            ValidateSlot(window.CompileDslDraft(dsl, scene).Scenario, _caster, _slot, _skillId);
            window.CreateAcceptanceDraft(template);
            window.Show();
            window.Focus();
            _status = "已打开验收草稿。请检查断言和场景站位，再从 Battle Scenario 保存。";
        }

        private static void ValidateSlot(TestScenario scenario, string caster, int slot, int skillId)
        {
            var actor = scenario.Actors.Single(item => string.Equals(item.Alias, caster, StringComparison.OrdinalIgnoreCase));
            if (!MobaResolvedHeroLoadoutResolver.TryResolve(MobaConfigLoader.LoadDefault(), actor.HeroId, out var resolved, out var error))
                throw new InvalidOperationException(error);
            if (actor.SkillIds is { Length: > 0 })
                resolved = new MobaResolvedHeroLoadout(resolved.HeroId, resolved.Character, resolved.AttributeTemplate,
                    resolved.BasicAttackSkillId, actor.SkillIds, resolved.PassiveSkillIds);
            if (!new MobaActorSkillLoadoutInitializer().TryPrepare(in resolved, out var loadout, out error))
                throw new InvalidOperationException(error);
            if (SkillRuntimeSlots.Find(loadout.ActiveSkills, slot)?.SkillId != skillId)
                throw new InvalidOperationException($"场景角色 {caster} 的槽位 {slot} 未装配技能 #{skillId}。");
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { _status = error.Message; }
        }
    }

    /// <summary>
    /// 将表单输入转换成现有 Flow 阶段和 Battle Scenario DSL，不修改作者数据。
    /// </summary>
    internal static class MobaProjectileDraft
    {
        internal sealed class RuleChoice
        {
            internal int Id { get; }
            internal string Name { get; }
            internal string Title => $"{Name} · #{Id}";
            internal string Actions { get; }
            internal string ShortActions { get; }
            internal bool HasShot { get; }
            internal bool CanEdit { get; }
            internal string PublishedPath { get; }
            internal string Group => HasShot ? "包含发射投射物" : "其他已发布 Trigger";

            internal RuleChoice(int id, string name, IReadOnlyList<string> actions, bool hasShot, bool canEdit, string publishedPath)
            {
                Id = id;
                Name = string.IsNullOrWhiteSpace(name) ? "Trigger" : name;
                HasShot = hasShot;
                CanEdit = canEdit;
                PublishedPath = publishedPath;
                Actions = actions.Count == 0 ? "未识别到直接动作" : string.Join("、", actions);
                ShortActions = actions.Count <= 3 ? Actions : string.Join("、", actions.Take(3)) + $" 等 {actions.Count} 项";
            }
        }

        internal static RuleChoice[] ReadPublishedRules()
        {
            var plans = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var sources = MobaSkillFlowWorkbench.ReadStageTriggerSources();
            var actionNames = new PlanActionModuleRegistry().Descriptors.ToDictionary(
                descriptor => TriggeringConstants.GetActionId(descriptor.ActionName).Value, descriptor => descriptor.ActionName);
            var publishedAggregate = MobaExplainPublishedContent.PublishedPath(MobaExplainPublishedContent.Triggers);
            var shoot = TriggeringConstants.ShootProjectileId.Value;
            return plans.Records.Where(record => record.TriggerId > 0).Select(record =>
            {
                var id = record.TriggerId;
                sources.TryGetValue(id, out var source);
                var overlay = content.RulePath(id);
                var row = content.Find(MobaExplainPublishedContent.Triggers, id);
                var name = row?.Value<string>("Name") ?? row?.Value<string>("name");
                if (string.IsNullOrWhiteSpace(name) && overlay == null) name = source.Name;
                var actions = ActionIds(record).Distinct().OrderByDescending(action => action == shoot).ToArray();
                var labels = actions.Select(action => action == shoot ? "发射投射物 (shoot_projectile)"
                    : actionNames.TryGetValue(action, out var actionName) ? actionName : $"动作 #{action}").ToArray();
                return new RuleChoice(id, name, labels, actions.Contains(shoot), overlay == null && source.Path != null,
                    overlay ?? publishedAggregate);
            }).OrderByDescending(rule => rule.HasShot).ThenBy(rule => rule.Id).ToArray();
        }

        internal static IEnumerable<int> ActionIds(TriggerPlanJsonDatabase.Record record) => record.ExecutionRoot == null
            ? record.Plan.Actions?.Select(action => action.Id.Value) ?? Enumerable.Empty<int>()
            : ActionIds(record.ExecutionRoot);

        private static IEnumerable<int> ActionIds(ITriggerPlanExecutable node)
        {
            if (node is ActionCallTriggerPlanExecutable action)
            {
                yield return action.Action.Id.Value;
                yield break;
            }
            IEnumerable<ITriggerPlanExecutable> children = node switch
            {
                CompositeTriggerPlanExecutableBase composite => composite.Children,
                IfTriggerPlanExecutable branch => new[] { branch.ThenBranch, branch.ElseBranch },
                ForEachTriggerPlanExecutable each => new[] { each.Child },
                RepeatTriggerPlanExecutable repeat => new[] { repeat.Child },
                UntilTriggerPlanExecutable until => new[] { until.Child },
                InvertTriggerPlanExecutable invert => new[] { invert.Child },
                ScheduledTriggerPlanExecutable schedule => new[] { schedule.Child },
                MetadataTriggerPlanExecutable metadata => new[] { metadata.Child },
                _ => Array.Empty<ITriggerPlanExecutable>()
            };
            foreach (var child in children)
                foreach (var id in ActionIds(child)) yield return id;
        }

        internal static SkillTimelinePhaseDef BuildPhase(int triggerId, int duration, int release)
        {
            if (triggerId <= 0) throw new ArgumentException("请填写已发布的发射 Trigger ID。");
            if (duration < MobaSkillFlowTimelineBinding.MinimumDurationMs)
                throw new ArgumentException($"ActionEditor 阶段时长至少为 {MobaSkillFlowTimelineBinding.MinimumDurationMs} ms。");
            if (release < 0 || release >= duration)
                throw new ArgumentException("发射打点必须大于等于 0，且早于阶段结束。");
            return new SkillTimelinePhaseDef
            {
                Timeline = new SkillTimelinePhaseDTO
                {
                    DurationMs = duration,
                    Events = new[] { new SkillTimelineEventDTO { AtMs = release, EffectId = triggerId, AbortOnFailure = true } }
                }
            };
        }

        internal static SkillTimelineEventDTO FindUniqueEffectPoint(SkillTimelinePhaseDTO timeline, int triggerId)
        {
            if (triggerId <= 0 || timeline?.Events == null) return null;
            var candidates = timeline.Events.Where(point => point != null && !point.RequestCastAction && point.EffectId == triggerId).Take(2).ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }

        internal static string BuildCaseDsl(int skillId, string caster, int slot, int damageId, Vector3 hit, Vector3 miss, bool expectHit)
        {
            if (skillId <= 0 || slot <= 0 || damageId <= 0 || !Regex.IsMatch(caster ?? "", @"\A[A-Za-z0-9_-]+\z"))
                throw new ArgumentException("请填写有效的技能槽、伤害配置 ID 与场景施法者别名（字母、数字、下划线或连字符）。");
            if (!Valid(hit) || !Valid(miss) || Vector3.Dot(hit.normalized, miss.normalized) > 0.999f)
                throw new ArgumentException("命中与落空方向必须有效且不同。");
            var direction = (expectHit ? hit : miss).normalized;
            var vector = FormattableString.Invariant($"{direction.x:G9},{direction.y:G9},{direction.z:G9}");
            return FormattableString.Invariant($"case skill-{skillId}-projectile-{(expectHit ? "hit" : "miss")}\ntag acceptance-template\nexecution settle=4500\nseed 12345\ncast {caster} slot={slot} at=600ms dir={vector}\nexpect trace SkillCast config={skillId}\nexpect {(expectHit ? "trace" : "no-trace")} DamageApply config={damageId}");

            static bool Valid(Vector3 value) => !float.IsNaN(value.sqrMagnitude) && !float.IsInfinity(value.sqrMagnitude) && value.sqrMagnitude > 0.0001f;
        }
    }
}

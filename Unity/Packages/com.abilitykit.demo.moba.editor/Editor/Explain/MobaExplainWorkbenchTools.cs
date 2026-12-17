using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Editor;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Editor.Windows;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.World.DI;
using AbilityKit.ActionEditorImpl;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Triggering.Runtime.Plan.Json;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 将发布引用路由到所属编辑工具；全量检查复用启动时的配置引用校验器。
    /// </summary>
    internal static class MobaExplainWorkbenchTools
    {
        private static (TextAsset Source, Action Return) _timelineReturn;

        [InitializeOnLoadMethod]
        private static void RegisterTimelineExplanationReturn() => NBC.ActionEditor.HeaderGUI.DrawSourceNavigation += DrawTimelineExplanationReturn;

        private static void DrawTimelineExplanationReturn()
        {
            var session = _timelineReturn;
            if (session.Return == null || session.Source != NBC.ActionEditor.App.TextAsset) return;
            if (!GUILayout.Button("返回技能说明", EditorStyles.toolbarButton, GUILayout.ExpandWidth(false))) return;
            EditorApplication.delayCall += () =>
            {
                if (_timelineReturn.Return != session.Return || session.Source != NBC.ActionEditor.App.TextAsset) return;
                if (NBC.ActionEditor.App.IsPlay) NBC.ActionEditor.App.Pause(true);
                session.Return();
            };
        }
        private const string Prefix = "moba_workbench/";
        private const string Authoring = Package + "Configs/MobaTriggerAuthoring/";
        private const string WorkbookRoot = "LubanConfig/Moba/Production/Datas/";
        private static readonly Dictionary<string, (string File, string Sheet)> Workbooks = new Dictionary<string, (string, string)>
        {
            [Heroes] = ("J-角色表.xlsx", "角色"),
            [Luban + "attribute_templates"] = ("J-角色表.xlsx", "属性模板"),
            [Skills] = ("J-技能表.xlsx", "技能"),
            [Passives] = ("J-技能表.xlsx", "被动技能"),
            [Luban + "skill_level_tables"] = ("J-技能表.xlsx", "技能等级"),
            [Luban + "skill_button_templates"] = ("J-技能表现表.xlsx", "技能按钮与瞄准"),
            [Luban + "search_query_templates"] = ("J-技能表.xlsx", "目标查询"),
            [Luban + "continuous_processes"] = ("J-效果表.xlsx", "持续流程"),
            [Buffs] = ("J-效果表.xlsx", "Buff"),
            [Projectiles] = ("J-投射物表.xlsx", "投射物"),
            [Areas] = ("J-投射物表.xlsx", "区域"),
            [Launchers] = ("J-投射物表.xlsx", "投射发射器"),
            [Luban + "models"] = ("M-模型表.xlsx", "模型资源"),
            [Luban + "model_animations"] = ("M-模型动作表.xlsx", "animations"),
            [Vfx] = ("T-特效表.xlsx", "特效资源"),
            [Presentation] = ("T-特效表.xlsx", "特效表现模板")
        };

        internal static void BuildHome(ExplainNode node, int issueCount)
        {
            node.SummaryLines.Add($"开发工具 · 发布数据读取问题 {issueCount} 条");
            node.SummaryLines.Add("问题页显示当前树与加载错误；全量检查读取发布二进制、Flow 和 Trigger，使用运行时引用规则，不写发布物。");
            node.SummaryLines.Add("全量检查不比较未发布编辑源，也不代替演出或战斗行为回归。");
            node.Actions.Add(ExplainAction.Navigate("检查已发布运行时引用", Route("validate")));
            node.Actions.Add(ExplainAction.Navigate("预检待发布 Luban 内容", Route("publication_preview")));
            node.Actions.Add(ExplainAction.Navigate("打开技能实演预览库", Route("preview")));
            node.Actions.Add(ExplainAction.Navigate("编辑 MOBA 状态机", Route("hfsm")));
            node.Actions.Add(ExplainAction.Navigate("打开 Trigger 工程", Route("asset", Authoring + "MobaTriggerAuthoringProject.asset")));
            node.Actions.Add(ExplainAction.Navigate("打开 Luban 源表目录", Route("workbook", WorkbookRoot)));
            node.Actions.Add(ExplainAction.Navigate("打开 MOBA 生产配置表", Route("mapped_workbooks")));
            node.Actions.Add(ExplainAction.Navigate("打开移动配置 / 轨迹预览", Route("motion_group")));
        }

        internal static NavigationTarget Route(string action, string value = null, string phase = null) =>
            NavigationTarget.OpenEditor(Prefix + action, new Dictionary<string, string> { ["value"] = value, ["phase"] = phase });

        internal static ExplainAction FlowAction(int skillId, int flowId = 0, string phaseId = null) =>
            ExplainAction.Navigate(phaseId == null ? "编辑技能管线" : "编辑所选阶段", NavigationTarget.OpenEditor(Prefix + "flow",
                new Dictionary<string, string> { ["skill"] = skillId.ToString(), ["value"] = flowId.ToString(), ["phase"] = phaseId }));

        internal static ExplainAction TimelinePointAction(string source, int triggerId, int atMs) =>
            ExplainAction.Navigate($"调整触发时点 · ActionEditor（{atMs} ms）", NavigationTarget.OpenEditor(Prefix + "timeline",
                new Dictionary<string, string> { ["value"] = source, ["trigger"] = triggerId.ToString(), ["atMs"] = atMs.ToString() }));

        internal static NavigationTarget SkillPreviewRoute(int id, bool passive, string title) =>
            NavigationTarget.OpenEditor(Prefix + "skill_preview", new Dictionary<string, string>
            {
                ["value"] = id.ToString(), ["kind"] = passive ? "passive" : "active", ["title"] = title
            });

        internal static void AddEditAction(ExplainNode node, string table, int id, string phaseId)
        {
            if (table == Buffs)
                node.Actions.Add(ExplainAction.Navigate("预览 Buff 表现", Route("buff_preview", id.ToString())));
            if (table is Passives or Buffs or Projectiles or Areas)
                node.Actions.Add(ExplainAction.Navigate("编辑 Trigger 引用", Route("trigger_workbook", id.ToString(), table.Substring(Luban.Length))));
            if (Workbooks.TryGetValue(table, out var workbook))
            {
                if (table == Luban + MobaTargetQueryWorkbook.TableId)
                    node.Actions.Add(ExplainAction.Navigate("编辑目标查询 / 范围预览", Route("target_query", id.ToString())));
                var key = table == Luban + "model_animations" ? "ModelId" : "Id";
                node.Actions.Add(ExplainAction.Navigate($"编辑 {workbook.Sheet} · {key}={id}", Route("workbook", WorkbookRoot + workbook.File)));
                if (table == Luban + "skill_level_tables")
                    node.Actions.Add(ExplainAction.Navigate("编辑技能等级参数工作簿", Route("workbook", WorkbookRoot + "J-技能等级参数表.xlsx")));
            }
            else if (table == Flows)
                node.Actions.Add(ExplainAction.Navigate("编辑 SkillFlowCO", Route("flow", id.ToString(), phaseId)));
            else if (table == Triggers)
                node.Actions.Add(ExplainAction.Navigate("编辑 Trigger 规则", Route("trigger", id.ToString())));
        }

        internal static bool HasWorkbookSource(string table, Lazy<string> repository) =>
            Workbooks.TryGetValue(table, out var workbook) && repository.Value is string root &&
            File.Exists(Path.Combine(root, WorkbookRoot, workbook.File));

        internal static SkillTimelinePhaseDef FindAuthoredTimeline(int flowId, string phaseId)
        {
            if (string.IsNullOrEmpty(phaseId)) return null;
            var asset = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
            var flows = asset?.dataList?.Where(item => item != null && item.Id == flowId).Take(2).ToArray();
            if (flows?.Length != 1) return null;
            var phases = FindPhases(flows[0].Phases, phaseId).Take(2).ToArray();
            return phases.Length == 1 ? phases[0] as SkillTimelinePhaseDef : null;
        }

        private static IEnumerable<SkillPhaseDef> FindPhases(IEnumerable<SkillPhaseDef> phases, string id)
        {
            if (phases == null) yield break;
            foreach (var phase in phases)
            {
                if (phase == null) continue;
                if (phase.PhaseId == id) yield return phase;
                IEnumerable<SkillPhaseDef> children = phase is SkillCompositePhaseDef composite ? composite.Children :
                    phase is SkillRepeatPhaseDef repeat ? new[] { repeat.Phase } : null;
                foreach (var nested in FindPhases(children, id)) yield return nested;
            }
        }

        internal static ExplainAction FindAuthoredTimelinePointAction(int flowId, string phaseId, int triggerId, int atMs)
        {
            var phase = FindAuthoredTimeline(flowId, phaseId);
            if (phase?.MobaLogicTimeline == null) return null;
            var source = MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(phase.MobaLogicTimeline));
            if (source == null) return null;
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>(source);
            if (text == null) return null;
            var draft = NBC.ActionEditor.Json.Deserialize(typeof(NBC.ActionEditor.Asset), text.text) as NBC.ActionEditor.Asset;
            draft?.Init();
            return FindTimelinePoint(draft, triggerId, atMs) == null ? null : TimelinePointAction(source, triggerId, atMs);
        }

        internal static void BindPrefab(ExplainNode node, ExplainResolveResult result, string resource)
        {
            var prefab = string.IsNullOrWhiteSpace(resource) ? null : Resources.Load<GameObject>(resource);
            if (prefab != null)
            {
                node.Actions.Add(ExplainAction.Navigate("定位已绑定 Prefab", Route("asset", AssetDatabase.GetAssetPath(prefab))));
                return;
            }
            node.Severity = ExplainSeverity.Warning;
            var issue = ExplainIssue.Create(ExplainSeverity.Warning, "Resources Prefab 未找到", $"{node.Title}: {resource}");
            issue.NodeId = node.NodeId;
            result.Issues.Add(issue);
        }

        internal static bool CanNavigate(NavigationTarget target) => target != null &&
            (target.Kind == "open_editor" && target.EditorId?.StartsWith(Prefix, StringComparison.Ordinal) == true ||
             target.Kind == "open_file" && target.FilePath?.StartsWith(Package, StringComparison.Ordinal) == true);

        internal static void Navigate(NavigationTarget target) => NavigateFromExplanation(target, null);

        internal static void NavigateFromExplanation(NavigationTarget target, Action returnToExplanation)
        {
            try
            {
                if (target.Kind == "open_file")
                {
                    var path = Absolute(target.FilePath);
                    if (!File.Exists(path)) throw new FileNotFoundException("发布文件不存在", path);
                    InternalEditorUtility.OpenFileAtLineExternal(path, Math.Max(1, target.Line));
                    return;
                }
                var extra = target.Extra;
                var value = extra?["value"];
                switch (target.EditorId.Substring(Prefix.Length))
                {
                    case "workbook": OpenWorkbook(value); break;
                    case "mapped_workbooks": MobaMappedWorkbookWindow.Open(); break;
                    case "trigger_workbook": MobaMappedWorkbookWindow.OpenTable(extra["phase"], value); break;
                    case "target_query": MobaMappedWorkbookWindow.OpenTable(MobaTargetQueryWorkbook.TableId, value); break;
                    case "motion_group": MobaMappedWorkbookWindow.OpenTable(MobaMotionGroupPreview.TableId, value); break;
                    case "flow":
                        MobaSkillFlowWorkbench.Open(extra.TryGetValue("skill", out var skill) ? int.Parse(skill) : 0,
                            int.Parse(value), extra.TryGetValue("phase", out var phase) ? phase : null, returnToExplanation: returnToExplanation);
                        break;
                    case "trigger": OpenTrigger(int.Parse(value), returnToExplanation: returnToExplanation); break;
                    case "asset": SelectAsset(value); break;
                    case "timeline":
                        OpenTimeline(value, extra, returnToExplanation);
                        break;
                    case "hfsm": MobaStateMachineAuthoringWindow.Open(); break;
                    case "animation_export": MobaCharacterAnimationSyncWindow.OpenForModel(int.Parse(value)); break;
                    case "preview": MobaSkillPreviewWindow.OpenCase(null); break;
                    case "buff_preview": MobaBuffPreviewWindow.Open(int.Parse(value)); break;
                    case "skill_preview": MobaSkillPreviewWindow.OpenSkill(int.Parse(value), extra["kind"] == "passive", extra["title"]); break;
                    case "validate": ShowValidation(); break;
                    case "publication_preview": MobaPublicationPreviewMenu.Preview(); break;
                }
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("MOBA 战斗工作台", error.Message, "关闭");
            }
        }

        private static void OpenTimeline(string source, IReadOnlyDictionary<string, string> parameters, Action returnToExplanation)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(source);
            if (asset == null) throw new FileNotFoundException("Timeline 编辑源不存在", source);
            var current = NBC.ActionEditor.App.TextAsset;
            if (current != null && current != asset && NBC.ActionEditor.App.CurrentSourceHasChanges() == true)
            {
                EditorUtility.DisplayDialog("ActionEditor", "当前时间轴有未保存修改，请先在 ActionEditor 中处理，再打开其他时间轴。", "关闭");
                return;
            }
            NBC.ActionEditor.ActionEditorWindow.OpenDirectorWindow();
            if (current != asset || NBC.ActionEditor.App.AssetData == null) NBC.ActionEditor.App.TextAsset = asset;
            if (NBC.ActionEditor.App.AssetData == null) throw new InvalidDataException("无法读取 Timeline 编辑源：" + source);
            _timelineReturn = (asset, returnToExplanation);
            if (returnToExplanation != null) MobaSkillFlowWorkbench.ClearTimelineReturn();
            var window = NBC.ActionEditor.App.Window;
            window?.Focus();
            if (parameters.TryGetValue("trigger", out var triggerText) && int.TryParse(triggerText, out var triggerId) &&
                parameters.TryGetValue("atMs", out var timeText) && int.TryParse(timeText, out var atMs))
            {
                var clip = FindTimelinePoint(NBC.ActionEditor.App.AssetData, triggerId, atMs);
                NBC.ActionEditor.App.Select(clip == null ? null : new NBC.ActionEditor.IDirectable[] { clip });
                if (clip != null) NBC.ActionEditor.App.Seek(clip.StartTime);
                else window?.ShowNotification(new GUIContent("未能唯一定位已发布打点；仅打开时间轴，不选择其他片段。"));
            }
            window?.Repaint();
        }

        internal static ExecuteEffect FindTimelinePoint(NBC.ActionEditor.Asset asset, int triggerId, int? atMs = null)
        {
            if (asset == null || triggerId <= 0 || atMs is < 0) return null;
            var matches = asset.groups.Where(group => group != null && group.IsActive)
                .SelectMany(group => group.Tracks).Where(track => track != null && track.IsActive)
                .SelectMany(track => track.Clips).OfType<ExecuteEffect>()
                .Where(clip => clip.effectId == triggerId && (!atMs.HasValue ||
                    Math.Round((double)clip.StartTime * 1000, MidpointRounding.AwayFromZero) == atMs.Value))
                .Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal static string FindRepository() => MobaEditorRepository.FindContaining(WorkbookRoot + "__tables__.xlsx");

        internal static void OpenPresentationWorkbook() => OpenWorkbook(WorkbookRoot + Workbooks[Presentation].File);

        private static void OpenWorkbook(string relativePath)
        {
            var repo = FindRepository() ?? throw new DirectoryNotFoundException("当前 Unity 工程找不到仓库中的 Luban 编辑源。请在完整仓库工程中打开。");
            var path = Path.Combine(repo, relativePath);
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Luban 编辑源不存在", path);
            if (Directory.Exists(path)) EditorUtility.RevealInFinder(Path.Combine(path, "__tables__.xlsx"));
            else EditorUtility.OpenWithDefaultApp(path);
        }

        internal static string FindTriggerModule(int id)
        {
            if (id <= 0) return null;
            string match = null;
            foreach (var item in ReadTriggerModules())
            {
                var count = item.Asset?.Module?.Triggers?.Count(trigger => trigger != null && trigger.Id == id) ?? 0;
                if (count == 0) continue;
                if (count > 1 || match != null) return null;
                match = item.Path;
            }
            return match;
        }

        internal static IEnumerable<(string Path, TriggerAuthoringModuleAsset Asset)> ReadTriggerModules() =>
            AssetDatabase.FindAssets("t:TriggerAuthoringModuleAsset", new[] { Authoring.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(path => (Path: path, Asset: AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(path)));

        private static void OpenTrigger(int id, Action replayPublishedCase = null, Action returnToExplanation = null)
        {
            var path = FindTriggerModule(id);
            var module = path == null ? null : AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(path);
            var release = replayPublishedCase != null && TriggerAuthoringMobaMigration.IsProductionModule(module)
                ? new TriggerReleasePanel(module, id, replayPublishedCase) : null;
            var actionLabel = release != null || replayPublishedCase == null ? null : new GUIContent("重跑原用例（已发布）",
                "仅读取已发布配置，不读取规则草稿。");
            Action draw = null;
            if (release != null) draw += release.Draw;
            if (returnToExplanation != null) draw += () =>
            {
                if (GUILayout.Button("返回技能说明", EditorStyles.toolbarButton)) EditorApplication.delayCall += returnToExplanation.Invoke;
            };
            if (!TriggerAuthoringWorkspaceWindow.TryOpenRule(module, id, replayPublishedCase, actionLabel, draw))
                throw new InvalidOperationException($"Trigger #{id} 未在当前编辑源中唯一定位。请从 Trigger 工程检查模块或未发布变更。");
            release?.Refresh();
        }

        private sealed class TriggerReleasePanel
        {
            private readonly TriggerAuthoringModuleAsset _module;
            private readonly int _ruleId;
            private readonly Action _replay;
            private TriggerAuthoringMobaMigration.PublicationPreview _preview;
            private string _error;
            private int _dirtyCount;

            internal TriggerReleasePanel(TriggerAuthoringModuleAsset module, int ruleId, Action replay)
            {
                _module = module;
                _ruleId = ruleId;
                _replay = replay;
            }

            private TriggerAuthoringMobaMigration.PublicationPreview Inspect() =>
                TriggerAuthoringMobaMigration.PreviewRuntimePublication(MobaSkillPipelineExporter.RepositoryRoot(), _ruleId);

            internal void Refresh() => Run(() =>
            {
                _preview = null;
                _preview = Inspect();
                _dirtyCount = EditorUtility.GetDirtyCount(_module);
            });

            internal void Draw()
            {
                var unsaved = EditorUtility.IsDirty(_module);
                var current = _preview != null && !unsaved && _dirtyCount == EditorUtility.GetDirtyCount(_module);
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                var status = unsaved ? "有未保存修改" : !current ? (_error == null ? "待预检" : "无法校验")
                    : _preview.ChangedRules.Contains(_ruleId) ? "已保存，待发布" : "与已发布执行计划一致";
                EditorGUILayout.LabelField($"MOBA 发布与验证 · 规则 #{_ruleId} · {status}", EditorStyles.boldLabel);
                if (current)
                {
                    var other = _preview.ChangedRules.Count(id => id != _ruleId);
                    var scope = $"上次预检：同批另有 {other} 条规则变更。";
                    if (_preview.HasChanges && _preview.ChangedRules.Length == 0) scope += " 聚合产物内容不一致。";
                    EditorGUILayout.LabelField(scope, EditorStyles.wordWrappedMiniLabel);
                    if (!string.IsNullOrEmpty(_preview.Blocker) && string.IsNullOrEmpty(_error))
                        EditorGUILayout.HelpBox(_preview.Blocker, MessageType.Warning);
                }
                if (_error != null) EditorGUILayout.HelpBox(_error, MessageType.Error);
                using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("保存并导出当前模块", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += Save;
                    if (GUILayout.Button("重新预检", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += Refresh;
                    if (GUILayout.Button(new GUIContent("预检发布并重跑原用例", "全量发布四个生产模块到 Unity 和 Console；校验成功才重跑。"),
                            EditorStyles.miniButton, GUILayout.ExpandWidth(false))) EditorApplication.delayCall += PublishAndReplay;
                    if (GUILayout.Button(new GUIContent("只重跑已发布", "不保存、不发布，也不验证未发布的修改。"),
                            EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += () => Run(_replay);
                }
            }

            private void Save() => Run(() =>
            {
                TriggerAuthoringMobaMigration.SaveProductionModuleSource(_module);
                _preview = null;
                _preview = Inspect();
                _dirtyCount = EditorUtility.GetDirtyCount(_module);
            });

            private void PublishAndReplay() => Run(() =>
            {
                _preview = null;
                var confirmed = _preview = Inspect();
                _dirtyCount = EditorUtility.GetDirtyCount(_module);
                if (!string.IsNullOrEmpty(confirmed.Blocker)) throw new InvalidOperationException(confirmed.Blocker);
                if (confirmed.HasChanges)
                {
                    var ids = string.Join("、", confirmed.ChangedRules.Take(12));
                    var changes = confirmed.ChangedRules.Length == 0 ? "未检出规则内容差异，执行计划文件不同。"
                        : $"有 {confirmed.ChangedRules.Length} 条规则变化：{ids}{(confirmed.ChangedRules.Length > 12 ? " 等" : "")}。";
                    if (!EditorUtility.DisplayDialog("确认 MOBA Trigger 全量发布",
                            $"将发布四个生产模块到 Unity 和 Console，不是单条规则。\n{changes}\n\n写入并核对成功后重跑原用例；不会刷新正在运行的战斗。",
                            "发布并重跑", "取消")) return;
                }
                TriggerAuthoringMobaMigration.PublishVerified(confirmed, confirmed.HasChanges ? Inspect() : confirmed, () =>
                {
                    if (confirmed.HasChanges) _preview = null;
                    _replay();
                });
            });

            private void Run(Action action)
            {
                if (_module == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
                _error = null;
                try { action(); }
                catch (Exception error) { _error = error.Message; }
                EditorWindow.focusedWindow?.Repaint();
            }
        }

        internal static void EditTrigger(int id, Action replayPublishedCase = null, Action returnToExplanation = null)
        {
            try { OpenTrigger(id, replayPublishedCase, returnToExplanation); }
            catch (Exception error) { EditorUtility.DisplayDialog("编辑 Trigger 规则", error.Message, "关闭"); }
        }

        internal static NavigationTarget TriggerEditorRoute(int id) => FindTriggerModule(id) != null
            ? Route("trigger", id.ToString()) : Route("asset", Authoring + "MobaTriggerAuthoringProject.asset");

        internal static ExplainAction TriggerSourceAction(int id, string rulePath) => rulePath != null
            ? ExplainAction.Navigate("打开规则源", NavigationTarget.OpenFile(rulePath))
            : FindTriggerModule(id) != null
                ? ExplainAction.Navigate("编辑 Trigger 规则", Route("trigger", id.ToString()))
                : ExplainAction.Navigate("查看 Trigger 发布 JSON", NavigationTarget.OpenFile(PublishedPath(Triggers)));

        private static void SelectAsset(string path)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset == null) throw new FileNotFoundException("编辑资产不存在", path);
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        internal static (MobaConfigDatabase Config, TriggerPlanJsonDatabase Triggers) ReadPublishedValidationInputs()
        {
            var loader = new ResourcesTextAssetLoader();
            return (ReadPublishedConfig(loader), ReadPublishedTriggerPlans(loader));
        }

        internal static MobaConfigDatabase ReadPublishedConfig(ResourcesTextAssetLoader loader = null)
        {
            loader ??= new ResourcesTextAssetLoader();
            var database = new MobaConfigDatabase(textAssetLoader: loader);
            new LubanGroupsMobaConfigLoadProfile(loader).Load(database);
            return database;
        }

        internal static TriggerPlanJsonDatabase ReadPublishedTriggerPlans(ResourcesTextAssetLoader loader = null) =>
            MobaTriggerPlanLoader.Load(new TriggerTextSource(loader ?? new ResourcesTextAssetLoader()),
                MobaTriggerPlanLoadProfile.Default, cueFactory: null);

        internal static MobaRuntimeValidationReport ValidatePublished()
        {
            var (database, triggers) = ReadPublishedValidationInputs();
            var report = new MobaRuntimeValidationReport();
            new MobaBattleConfigReferenceValidator().Validate(new MobaRuntimeValidationContext(new PublishedServices(database, triggers), "ability-explain"), report);
            return report;
        }

        private sealed class TriggerTextSource : IFileSystemTextLoader
        {
            private readonly ResourcesTextAssetLoader _loader;

            internal TriggerTextSource(ResourcesTextAssetLoader loader) => _loader = loader;
            public bool TryLoad(string id, out string text) => _loader.TryLoadText(id, out text);
            public IEnumerable<string> GetFiles(string directory, string pattern) => _loader.GetTextAssetPaths(directory, pattern);
        }

        private static void ShowValidation()
        {
            var report = ValidatePublished();
            var status = report.ErrorCount > 0 ? "未通过" : report.WarningCount > 0 ? "通过（有警告）" : "通过";
            var summary = $"已发布运行时引用检查：{status} · {report.ErrorCount} 个错误，{report.WarningCount} 个警告";
            Debug.Log($"{summary}\n{report.FormatAllEntries(0)}");
            EditorUtility.DisplayDialog("MOBA 配置校验", summary + "\n完整明细见 Unity Console；未修改或发布配置。", "关闭");
        }

        private sealed class PublishedServices : IWorldResolver
        {
            private readonly Dictionary<Type, object> _services;

            internal PublishedServices(MobaConfigDatabase config, TriggerPlanJsonDatabase triggers)
            {
                _services = new Dictionary<Type, object> { [typeof(MobaConfigDatabase)] = config, [typeof(TriggerPlanJsonDatabase)] = triggers };
            }

            public object Resolve(Type serviceType) => _services[serviceType];
            public T Resolve<T>() => (T)Resolve(typeof(T));
            public bool TryResolve(Type serviceType, out object instance) => _services.TryGetValue(serviceType, out instance);
            public bool TryResolve<T>(out T instance)
            {
                instance = TryResolve(typeof(T), out var value) ? (T)value : default;
                return instance != null;
            }
        }
    }
}

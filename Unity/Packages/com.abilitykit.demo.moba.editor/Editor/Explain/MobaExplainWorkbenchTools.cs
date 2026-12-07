using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Editor;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.World.DI;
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
            [Luban + "model_animations"] = ("model-animations.xlsx", "animations"),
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
        }

        internal static NavigationTarget Route(string action, string value = null, string phase = null) =>
            NavigationTarget.OpenEditor(Prefix + action, new Dictionary<string, string> { ["value"] = value, ["phase"] = phase });

        internal static ExplainAction FlowAction(int skillId, int flowId = 0, string phaseId = null) =>
            ExplainAction.Navigate(phaseId == null ? "编辑技能管线" : "编辑所选阶段", NavigationTarget.OpenEditor(Prefix + "flow",
                new Dictionary<string, string> { ["skill"] = skillId.ToString(), ["value"] = flowId.ToString(), ["phase"] = phaseId }));

        internal static NavigationTarget SkillPreviewRoute(int id, bool passive, string title) =>
            NavigationTarget.OpenEditor(Prefix + "skill_preview", new Dictionary<string, string>
            {
                ["value"] = id.ToString(), ["kind"] = passive ? "passive" : "active", ["title"] = title
            });

        internal static void AddEditAction(ExplainNode node, string table, int id, string phaseId)
        {
            if (Workbooks.TryGetValue(table, out var workbook))
            {
                var key = table == Luban + "model_animations" ? "ModelId" : "Id";
                node.Actions.Add(ExplainAction.Navigate($"编辑 {workbook.Sheet} · {key}={id}", Route("workbook", WorkbookRoot + workbook.File)));
                if (table == Luban + "skill_level_tables")
                    node.Actions.Add(ExplainAction.Navigate("编辑技能等级参数工作簿", Route("workbook", WorkbookRoot + "moba-skill-level-parameters.xlsx")));
            }
            else if (table == Flows)
                node.Actions.Add(ExplainAction.Navigate("编辑 SkillFlowCO", Route("flow", id.ToString(), phaseId)));
            else if (table == Triggers)
                node.Actions.Add(ExplainAction.Navigate("定位 Trigger 编辑模块", Route("trigger", id.ToString())));
        }

        internal static bool HasWorkbookSource(string table, Lazy<string> repository) =>
            Workbooks.TryGetValue(table, out var workbook) && repository.Value is string root &&
            File.Exists(Path.Combine(root, WorkbookRoot, workbook.File));

        internal static SkillTimelinePhaseDef FindAuthoredTimeline(int flowId, string phaseId)
        {
            if (string.IsNullOrEmpty(phaseId)) return null;
            var asset = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
            var flow = asset?.dataList?.FirstOrDefault(item => item != null && item.Id == flowId);
            return FindTimeline(flow?.Phases, phaseId);
        }

        private static SkillTimelinePhaseDef FindTimeline(IEnumerable<SkillPhaseDef> phases, string id)
        {
            if (phases == null) return null;
            foreach (var phase in phases)
            {
                if (phase is SkillTimelinePhaseDef timeline && phase.PhaseId == id) return timeline;
                var nested = phase is SkillCompositePhaseDef composite ? FindTimeline(composite.Children, id) :
                    phase is SkillRepeatPhaseDef repeat ? FindTimeline(new[] { repeat.Phase }, id) : null;
                if (nested != null) return nested;
            }
            return null;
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

        internal static void Navigate(NavigationTarget target)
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
                    case "flow":
                        MobaSkillFlowWorkbench.Open(extra.TryGetValue("skill", out var skill) ? int.Parse(skill) : 0,
                            int.Parse(value), extra["phase"]);
                        break;
                    case "trigger": OpenTrigger(int.Parse(value)); break;
                    case "asset": SelectAsset(value); break;
                    case "timeline":
                        var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(value);
                        if (asset == null) throw new FileNotFoundException("Timeline 编辑源不存在", value);
                        NBC.ActionEditor.ActionEditorWindow.OpenDirectorWindow();
                        NBC.ActionEditor.App.TextAsset = asset;
                        break;
                    case "hfsm": MobaStateMachineAuthoringWindow.Open(); break;
                    case "animation_export": MobaCharacterAnimationSyncWindow.OpenForModel(int.Parse(value)); break;
                    case "preview": MobaSkillPreviewWindow.OpenCase(null); break;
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

        internal static string FindRepository() => MobaEditorRepository.FindContaining(WorkbookRoot + "__tables__.xlsx");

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
            var matches = ReadTriggerModules()
                .Where(item => item.Asset?.Module?.Triggers?.Any(trigger => trigger != null && trigger.Id == id) == true)
                .Select(item => item.Path).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal static IEnumerable<(string Path, TriggerAuthoringModuleAsset Asset)> ReadTriggerModules() =>
            AssetDatabase.FindAssets("t:TriggerAuthoringModuleAsset", new[] { Authoring.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(path => (Path: path, Asset: AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(path)));

        private static void OpenTrigger(int id)
        {
            var module = FindTriggerModule(id);
            if (module == null) throw new InvalidOperationException($"Trigger #{id} 未在当前编辑源中唯一定位。请从 Trigger 工程检查模块或未发布变更。");
            SelectAsset(module);
        }

        internal static NavigationTarget TriggerEditorRoute(int id) => FindTriggerModule(id) != null
            ? Route("trigger", id.ToString()) : Route("asset", Authoring + "MobaTriggerAuthoringProject.asset");

        internal static ExplainAction TriggerSourceAction(int id, string rulePath) => rulePath != null
            ? ExplainAction.Navigate("打开规则源", NavigationTarget.OpenFile(rulePath))
            : FindTriggerModule(id) != null
                ? ExplainAction.Navigate("定位 Trigger 编辑模块", Route("trigger", id.ToString()))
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
            var database = new MobaConfigDatabase(textAssetLoader: loader);
            new LubanGroupsMobaConfigLoadProfile(loader).Load(database);
            var triggers = MobaTriggerPlanLoader.Load(new TriggerTextSource(loader), MobaTriggerPlanLoadProfile.Default, cueFactory: null);
            return (database, triggers);
        }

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

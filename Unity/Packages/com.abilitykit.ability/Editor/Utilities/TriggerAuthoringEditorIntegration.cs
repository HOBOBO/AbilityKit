#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Editor.Platform.Commands;
using AbilityKit.Editor.Platform.Core;
using AbilityKit.Editor.Platform.Diagnostics;
using AbilityKit.Editor.Platform.Localization;
using UnityEditor;

namespace AbilityKit.Ability.Editor.Utilities
{
    [InitializeOnLoad]
    internal static class TriggerAuthoringEditorIntegration
    {
        internal const string ModuleId = "abilitykit.trigger-authoring";

        private static readonly IDisposable LocalizationRegistration;

        static TriggerAuthoringEditorIntegration()
        {
            LocalizationRegistration =
                AbilityKitEditorPlatform.Localization.RegisterSource(CreateLocalizationSource());
        }

        internal static IEditorLocalization Localization
        {
            get
            {
                _ = LocalizationRegistration;
                return AbilityKitEditorPlatform.Localization;
            }
        }

        internal static string T(string key) => Localization.Get("abilitykit.trigger.ui." + key);

        internal static string F(string key, params object[] args) => Localization.Format("abilitykit.trigger.ui." + key, args);

        internal static IEditorLocalizationSource CreateLocalizationSource()
        {
            return new DictionaryEditorLocalizationSource(
                ModuleId,
                new Dictionary<string, IReadOnlyDictionary<string, string>>
                {
                    ["en"] = new Dictionary<string, string>
                    {
                        ["abilitykit.trigger.command.create-project"] = "创建项目",
                        ["abilitykit.trigger.command.create-project.tooltip"] = "运行项目初始化向导（目录与起始模块）",
                        ["abilitykit.trigger.command.validate-all"] = "校验全部",
                        ["abilitykit.trigger.command.validate-all.tooltip"] = "校验全部触发器编辑项目",
                        ["abilitykit.trigger.command.refresh"] = "刷新",
                        ["abilitykit.trigger.command.refresh.tooltip"] = "刷新项目与模块",
                        ["abilitykit.trigger.command.import"] = "导入",
                        ["abilitykit.trigger.command.import.tooltip"] = "将 Source JSON 导入当前资产",
                        ["abilitykit.trigger.command.export-source"] = "导出",
                        ["abilitykit.trigger.command.export-source.tooltip"] = "将当前资产导出为 Source JSON",
                        ["abilitykit.trigger.command.export-runtime"] = "运行时",
                        ["abilitykit.trigger.command.export-runtime.tooltip"] = "编译并导出 Runtime Plan JSON",
                        ["abilitykit.trigger.command.validate"] = "校验",
                        ["abilitykit.trigger.command.validate.tooltip"] = "刷新校验诊断",
                        ["abilitykit.trigger.command.export-project"] = "导出运行时",
                        ["abilitykit.trigger.command.export-project.tooltip"] = "编译并导出当前项目",
                        ["abilitykit.trigger.sourceSync.title"] = "源同步",
                        ["abilitykit.trigger.sourceSync.noModule"] = "未选择模块。",
                        ["abilitykit.trigger.ui.source"] = "源",
                        ["abilitykit.trigger.ui.import"] = "导入",
                        ["abilitykit.trigger.ui.dismiss"] = "忽略",
                        ["abilitykit.trigger.ui.module-id"] = "模块 ID",
                        ["abilitykit.trigger.ui.display-name"] = "显示名称",
                        ["abilitykit.trigger.ui.kind"] = "类型",
                        ["abilitykit.trigger.ui.author"] = "作者",
                        ["abilitykit.trigger.ui.description"] = "描述",
                        ["abilitykit.trigger.ui.group"] = "分组",
                        ["abilitykit.trigger.ui.filter"] = "筛选",
                        ["abilitykit.trigger.ui.no-triggers-match"] = "没有触发器匹配当前搜索条件。",
                        ["abilitykit.trigger.ui.duplicate"] = "复制",
                        ["abilitykit.trigger.ui.delete"] = "删除",
                        ["abilitykit.trigger.ui.visible"] = "显示 {0}",
                        ["abilitykit.trigger.ui.hidden-by-filter"] = "所选触发器已被当前搜索或筛选条件隐藏。",
                        ["abilitykit.trigger.ui.select-or-add-trigger"] = "请选择或新增一个触发器。",
                        ["abilitykit.trigger.ui.create-trigger"] = "创建触发器",
                        ["abilitykit.trigger.ui.event"] = "事件",
                        ["abilitykit.trigger.ui.allow-external"] = "允许外部调用",
                        ["abilitykit.trigger.ui.note"] = "备注",
                        ["abilitykit.trigger.ui.cue-id"] = "表现 ID",
                        ["abilitykit.trigger.ui.stop-on-success"] = "成功时停止",
                        ["abilitykit.trigger.ui.stop-on-failure"] = "失败时停止",
                        ["abilitykit.trigger.ui.template-ref-missing"] = "项目目录中的模板引用缺失或不明确。",
                        ["abilitykit.trigger.ui.template-bindings-null"] = "模板绑定集合为空。",
                        ["abilitykit.trigger.ui.binding-value-null"] = "绑定值为空。",
                        ["abilitykit.trigger.ui.using-template-default"] = "使用模板默认值",
                        ["abilitykit.trigger.ui.required-binding-missing"] = "缺少必需的绑定。",
                        ["abilitykit.trigger.ui.add-format"] = "添加 {0}",
                        ["abilitykit.trigger.ui.paste-format"] = "粘贴 {0}",
                        ["abilitykit.trigger.ui.disabled-nodes-note"] = "禁用的节点仍会保留在 Source JSON 中，但校验和 Runtime Plan 导出会忽略它们。",
                        ["abilitykit.trigger.ui.unknown-node-descriptor"] = "未知节点描述符，现有参数将继续保留。",
                        ["abilitykit.trigger.ui.add"] = "添加",
                        ["abilitykit.trigger.ui.add-raw-argument"] = "添加原始参数",
                        ["abilitykit.trigger.ui.value"] = "值",
                        ["abilitykit.trigger.ui.values"] = "值列表",
                        ["abilitykit.trigger.ui.choose-value-type"] = "请选择值类型。",
                        ["abilitykit.trigger.ui.fields"] = "字段",
                        ["abilitykit.trigger.ui.type"] = "类型",
                        ["abilitykit.trigger.ui.add-field"] = "添加字段",
                        ["abilitykit.trigger.ui.add-extra-field"] = "添加额外字段",
                        ["abilitykit.trigger.ui.default-value"] = "默认值",
                        ["abilitykit.trigger.ui.local-var-key-required"] = "必须填写本地变量 Key。",
                        ["abilitykit.trigger.ui.duplicate-local-var"] = "当前作用域中存在重复的本地变量 Key。",
                        ["abilitykit.trigger.ui.shadows-module-var"] = "此触发器的本地变量与模块中同名的本地变量冲突。",
                        ["abilitykit.trigger.ui.add-root"] = "添加根节点",
                        ["abilitykit.trigger.ui.disabled-groups-note"] = "禁用的分组引用仍会保留在 Source JSON 中，但校验和 Runtime Plan 导出会忽略它们。",
                        ["abilitykit.trigger.ui.focused-format"] = "当前定位：{0}",
                        ["abilitykit.trigger.ui.clear"] = "清除",
                        ["abilitykit.trigger.ui.no-diagnostics"] = "暂无诊断。",
                        ["abilitykit.trigger.ui.template-id"] = "模板 ID",
                        ["abilitykit.trigger.ui.version"] = "版本",
                        ["abilitykit.trigger.ui.source-note"] = "来源备注",
                        ["abilitykit.trigger.ui.has-default"] = "包含默认值",
                        ["abilitykit.trigger.ui.add-parameter"] = "添加参数",
                        ["abilitykit.trigger.ui.template-trees-note"] = "模板树不能引用模块级分组。",
                        ["abilitykit.trigger.ui.group-reference"] = "分组引用",
                        ["abilitykit.trigger.ui.clear-group-reference"] = "清除分组引用",
                        ["abilitykit.trigger.ui.children-format"] = "子节点（{0}）",
                        ["abilitykit.trigger.ui.unknown-argument-format"] = "未知参数“{0}”已保留。",
                        ["abilitykit.trigger.ui.output-root"] = "输出根目录",
                        ["abilitykit.trigger.ui.browse"] = "浏览",
                        ["abilitykit.trigger.ui.export-all-runtime-plans"] = "导出全部 Runtime Plan",
                        ["abilitykit.trigger.ui.validate"] = "校验",
                        ["abilitykit.trigger.ui.export-runtime"] = "导出运行时",
                        ["abilitykit.trigger.ui.not-validated-yet"] = "尚未校验。",
                        ["abilitykit.trigger.ui.no-references"] = "当前项目中未找到引用。",
                        ["abilitykit.trigger.ui.select"] = "选择",
                        ["abilitykit.trigger.ui.sync-state"] = "同步状态",
                        ["abilitykit.trigger.ui.open-source-json"] = "打开 Source JSON",
                        ["abilitykit.trigger.ui.reveal-source"] = "定位源文件",
                        ["abilitykit.trigger.ui.overwrite-warning"] = "本次导入会覆盖本地资产改动。",
                        ["abilitykit.trigger.ui.summary"] = "摘要",
                        ["abilitykit.trigger.ui.no-structural-changes"] = "未检测到结构变更。",
                        ["abilitykit.trigger.ui.cancel"] = "取消",
                        ["abilitykit.trigger.ui.load-moba-defaults"] = "加载 MOBA 默认配置",
                        ["abilitykit.trigger.ui.scan-assemblies"] = "扫描程序集",
                        ["abilitykit.trigger.ui.expression"] = "表达式",
                        ["abilitykit.trigger.ui.path"] = "路径",
                        ["abilitykit.trigger.ui.search"] = "搜索",
                        ["abilitykit.trigger.ui.id"] = "ID",
                        ["abilitykit.trigger.ui.ok"] = "确定"
                    },
                    ["zh-CN"] = new Dictionary<string, string>
                    {
                        ["abilitykit.trigger.command.create-project"] = "创建项目",
                        ["abilitykit.trigger.command.create-project.tooltip"] = "运行项目初始化向导（目录与起始模块）",
                        ["abilitykit.trigger.command.validate-all"] = "校验全部",
                        ["abilitykit.trigger.command.validate-all.tooltip"] = "校验全部触发器编辑项目",
                        ["abilitykit.trigger.command.refresh"] = "刷新",
                        ["abilitykit.trigger.command.refresh.tooltip"] = "刷新项目与模块",
                        ["abilitykit.trigger.command.import"] = "导入",
                        ["abilitykit.trigger.command.import.tooltip"] = "将 Source JSON 导入当前资产",
                        ["abilitykit.trigger.command.export-source"] = "导出",
                        ["abilitykit.trigger.command.export-source.tooltip"] = "将当前资产导出为 Source JSON",
                        ["abilitykit.trigger.command.export-runtime"] = "运行时",
                        ["abilitykit.trigger.command.export-runtime.tooltip"] = "编译并导出 Runtime Plan JSON",
                        ["abilitykit.trigger.command.validate"] = "校验",
                        ["abilitykit.trigger.command.validate.tooltip"] = "刷新校验诊断",
                        ["abilitykit.trigger.command.export-project"] = "导出运行时",
                        ["abilitykit.trigger.command.export-project.tooltip"] = "编译并导出当前项目",
                        ["abilitykit.trigger.sourceSync.title"] = "源同步",
                        ["abilitykit.trigger.sourceSync.noModule"] = "未选择模块。",
                        ["abilitykit.trigger.ui.source"] = "源",
                        ["abilitykit.trigger.ui.import"] = "导入",
                        ["abilitykit.trigger.ui.dismiss"] = "忽略",
                        ["abilitykit.trigger.ui.module-id"] = "模块 Id",
                        ["abilitykit.trigger.ui.display-name"] = "显示名",
                        ["abilitykit.trigger.ui.kind"] = "类型",
                        ["abilitykit.trigger.ui.author"] = "作者",
                        ["abilitykit.trigger.ui.description"] = "描述",
                        ["abilitykit.trigger.ui.group"] = "分组",
                        ["abilitykit.trigger.ui.filter"] = "筛选",
                        ["abilitykit.trigger.ui.no-triggers-match"] = "没有触发器匹配当前搜索。",
                        ["abilitykit.trigger.ui.duplicate"] = "复制",
                        ["abilitykit.trigger.ui.delete"] = "删除",
                        ["abilitykit.trigger.ui.visible"] = "可见 {0}",
                        ["abilitykit.trigger.ui.hidden-by-filter"] = "选中的触发器被当前搜索或筛选隐藏。",
                        ["abilitykit.trigger.ui.select-or-add-trigger"] = "选择或新增一个触发器。",
                        ["abilitykit.trigger.ui.create-trigger"] = "创建触发器",
                        ["abilitykit.trigger.ui.event"] = "事件",
                        ["abilitykit.trigger.ui.allow-external"] = "允许外部",
                        ["abilitykit.trigger.ui.note"] = "备注",
                        ["abilitykit.trigger.ui.cue-id"] = "表现 Id",
                        ["abilitykit.trigger.ui.stop-on-success"] = "成功时停止",
                        ["abilitykit.trigger.ui.stop-on-failure"] = "失败时停止",
                        ["abilitykit.trigger.ui.template-ref-missing"] = "项目目录中的模板引用缺失或不明确。",
                        ["abilitykit.trigger.ui.template-bindings-null"] = "模板绑定集合为空。",
                        ["abilitykit.trigger.ui.binding-value-null"] = "绑定值为空。",
                        ["abilitykit.trigger.ui.using-template-default"] = "使用模板默认值",
                        ["abilitykit.trigger.ui.required-binding-missing"] = "缺少必需的绑定。",
                        ["abilitykit.trigger.ui.add-format"] = "添加 {0}",
                        ["abilitykit.trigger.ui.paste-format"] = "粘贴 {0}",
                        ["abilitykit.trigger.ui.disabled-nodes-note"] = "禁用的节点保留在源 JSON 中，但校验和运行时计划导出会忽略它们。",
                        ["abilitykit.trigger.ui.unknown-node-descriptor"] = "未知节点描述符，保留现有参数。",
                        ["abilitykit.trigger.ui.add"] = "添加",
                        ["abilitykit.trigger.ui.add-raw-argument"] = "添加原始参数",
                        ["abilitykit.trigger.ui.value"] = "值",
                        ["abilitykit.trigger.ui.values"] = "值列表",
                        ["abilitykit.trigger.ui.choose-value-type"] = "选择一个值类型。",
                        ["abilitykit.trigger.ui.fields"] = "字段",
                        ["abilitykit.trigger.ui.type"] = "类型",
                        ["abilitykit.trigger.ui.add-field"] = "添加字段",
                        ["abilitykit.trigger.ui.add-extra-field"] = "添加额外字段",
                        ["abilitykit.trigger.ui.default-value"] = "默认值",
                        ["abilitykit.trigger.ui.local-var-key-required"] = "需要本地变量 key。",
                        ["abilitykit.trigger.ui.duplicate-local-var"] = "此作用域内本地变量 key 重复。",
                        ["abilitykit.trigger.ui.shadows-module-var"] = "此触发器的本地变量与同 key 的模块本地变量冲突。",
                        ["abilitykit.trigger.ui.add-root"] = "添加根节点",
                        ["abilitykit.trigger.ui.disabled-groups-note"] = "禁用的分组引用保留在源 JSON 中，但校验和运行时计划导出会忽略它们。",
                        ["abilitykit.trigger.ui.focused-format"] = "聚焦: {0}",
                        ["abilitykit.trigger.ui.clear"] = "清除",
                        ["abilitykit.trigger.ui.no-diagnostics"] = "无诊断。",
                        ["abilitykit.trigger.ui.template-id"] = "模板 Id",
                        ["abilitykit.trigger.ui.version"] = "版本",
                        ["abilitykit.trigger.ui.source-note"] = "源备注",
                        ["abilitykit.trigger.ui.has-default"] = "有默认值",
                        ["abilitykit.trigger.ui.add-parameter"] = "添加参数",
                        ["abilitykit.trigger.ui.template-trees-note"] = "模板树不能引用模块级分组。",
                        ["abilitykit.trigger.ui.group-reference"] = "分组引用",
                        ["abilitykit.trigger.ui.clear-group-reference"] = "清除分组引用",
                        ["abilitykit.trigger.ui.children-format"] = "子节点 ({0})",
                        ["abilitykit.trigger.ui.unknown-argument-format"] = "未知参数 '{0}' 已保留。",
                        ["abilitykit.trigger.ui.output-root"] = "输出根目录",
                        ["abilitykit.trigger.ui.browse"] = "浏览",
                        ["abilitykit.trigger.ui.export-all-runtime-plans"] = "导出全部运行时计划",
                        ["abilitykit.trigger.ui.validate"] = "校验",
                        ["abilitykit.trigger.ui.export-runtime"] = "导出运行时",
                        ["abilitykit.trigger.ui.not-validated-yet"] = "尚未校验。",
                        ["abilitykit.trigger.ui.no-references"] = "此项目未找到引用。",
                        ["abilitykit.trigger.ui.select"] = "选择",
                        ["abilitykit.trigger.ui.sync-state"] = "同步状态",
                        ["abilitykit.trigger.ui.open-source-json"] = "打开源 JSON",
                        ["abilitykit.trigger.ui.reveal-source"] = "定位源文件",
                        ["abilitykit.trigger.ui.overwrite-warning"] = "此导入会覆盖本地资产改动。",
                        ["abilitykit.trigger.ui.summary"] = "摘要",
                        ["abilitykit.trigger.ui.no-structural-changes"] = "未检测到结构变更。",
                        ["abilitykit.trigger.ui.cancel"] = "取消",
                        ["abilitykit.trigger.ui.load-moba-defaults"] = "加载 MOBA 默认",
                        ["abilitykit.trigger.ui.scan-assemblies"] = "扫描程序集",
                        ["abilitykit.trigger.ui.expression"] = "表达式",
                        ["abilitykit.trigger.ui.path"] = "路径",
                        ["abilitykit.trigger.ui.search"] = "搜索",
                        ["abilitykit.trigger.ui.id"] = "ID",
                        ["abilitykit.trigger.ui.ok"] = "确定"
                    }
                });
        }
    }

    internal static class TriggerAuthoringCommandIds
    {
        internal const string CreateProject = "trigger.workspace.create-project";
        internal const string ValidateAll = "trigger.workspace.validate-all";
        internal const string Refresh = "trigger.workspace.refresh";
        internal const string Import = "trigger.module.import";
        internal const string ExportSource = "trigger.module.export-source";
        internal const string ExportRuntime = "trigger.module.export-runtime";
        internal const string Validate = "trigger.module.validate";
        internal const string ValidateProject = "trigger.project.validate";
        internal const string ExportProject = "trigger.project.export-runtime";
    }

    internal static class TriggerAuthoringCommandFactory
    {
        internal static IReadOnlyList<EditorCommand> CreateWorkspace(
            Action createProject,
            Action validateAll,
            Action refresh,
            Action validateProject,
            Action exportProject,
            Func<bool> hasProject)
        {
            if (hasProject == null) throw new ArgumentNullException(nameof(hasProject));
            return new[]
            {
                Command(TriggerAuthoringCommandIds.CreateProject, "create-project", createProject),
                Command(TriggerAuthoringCommandIds.ValidateAll, "validate-all", validateAll),
                Command(TriggerAuthoringCommandIds.Refresh, "refresh", refresh),
                Command(TriggerAuthoringCommandIds.ValidateProject, "validate", validateProject, _ => hasProject()),
                Command(TriggerAuthoringCommandIds.ExportProject, "export-project", exportProject, _ => hasProject())
            };
        }

        internal static IReadOnlyList<EditorCommand> CreateModule(
            Action import,
            Action exportSource,
            Action exportRuntime,
            Action validate,
            Func<bool> hasAsset)
        {
            if (hasAsset == null) throw new ArgumentNullException(nameof(hasAsset));
            Func<EditorCommandContext, bool> enabled = _ => hasAsset();
            return new[]
            {
                Command(TriggerAuthoringCommandIds.Import, "import", import, enabled),
                Command(TriggerAuthoringCommandIds.ExportSource, "export-source", exportSource, enabled),
                Command(TriggerAuthoringCommandIds.ExportRuntime, "export-runtime", exportRuntime, enabled),
                Command(TriggerAuthoringCommandIds.Validate, "validate", validate, enabled)
            };
        }

        private static EditorCommand Command(
            string id,
            string resourceName,
            Action execute,
            Func<EditorCommandContext, bool> canExecute = null)
        {
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            var key = "abilitykit.trigger.command." + resourceName;
            return new EditorCommand(
                id,
                key,
                _ => execute(),
                key + ".tooltip",
                canExecute: canExecute);
        }
    }

    internal static class TriggerAuthoringDiagnosticAdapter
    {
        internal static EditorDiagnosticCollection Adapt(
            IEnumerable<TriggerAuthoringDiagnostic> source,
            UnityEngine.Object target = null,
            Action<string> locatePath = null)
        {
            return AdaptBound(source, target, locatePath == null ? null : path => () => locatePath(path));
        }

        /// <summary>
        /// 在生成列表时绑定定位动作，使调用方能保留当时的目标而非仅保留路径。
        /// </summary>
        internal static EditorDiagnosticCollection AdaptBound(
            IEnumerable<TriggerAuthoringDiagnostic> source,
            UnityEngine.Object target,
            Func<string, Action> bindPath)
        {
            return AdaptDiagnostics(source, target, item => bindPath?.Invoke(item.Path));
        }

        /// <summary>
        /// 在生成列表时保留展开信息和原始诊断路径，供定位动作绑定可编辑来源。
        /// </summary>
        internal static EditorDiagnosticCollection AdaptDiagnostics(
            IEnumerable<TriggerAuthoringDiagnostic> source,
            UnityEngine.Object target,
            Func<TriggerAuthoringDiagnostic, Action> bind)
        {
            var collection = new EditorDiagnosticCollection();
            if (source == null) return collection;

            foreach (var diagnostic in source)
            {
                if (diagnostic == null) continue;
                var path = diagnostic.Path;
                var locate = !string.IsNullOrWhiteSpace(path) ? bind?.Invoke(diagnostic) : null;
                collection.Add(new EditorDiagnostic(
                    diagnostic.Code,
                    MapSeverity(diagnostic.Severity),
                    diagnostic.Message,
                    path,
                    target,
                    locate));
            }

            return collection;
        }

        private static EditorDiagnosticSeverity MapSeverity(
            TriggerAuthoringDiagnosticSeverity severity)
        {
            switch (severity)
            {
                case TriggerAuthoringDiagnosticSeverity.Error:
                    return EditorDiagnosticSeverity.Error;
                case TriggerAuthoringDiagnosticSeverity.Warning:
                    return EditorDiagnosticSeverity.Warning;
                default:
                    return EditorDiagnosticSeverity.Info;
            }
        }
    }

    /// <summary>
    /// 将项目级诊断定位到资产及其内部路径；缺失目标时保留可编辑的上级资产。
    /// </summary>
    internal readonly struct TriggerAuthoringProjectDiagnosticLocation
    {
        internal readonly UnityEngine.Object Asset;
        internal readonly string DetailPath;
        internal readonly int ItemIndex;

        private TriggerAuthoringProjectDiagnosticLocation(UnityEngine.Object asset, string detailPath = null, int itemIndex = -1)
        {
            Asset = asset;
            DetailPath = detailPath;
            ItemIndex = itemIndex;
        }

        /// <summary>
        /// 保留生成诊断时的归属和条目。原位置不再指向同一条目时返回空，不尝试按旧索引跳转。
        /// </summary>
        internal static Func<TriggerAuthoringProjectDiagnosticLocation?> Bind(TriggerAuthoringProjectAsset project, string path,
            bool expandedNodePath = false)
        {
            var original = Resolve(project, path);
            var module = original.Asset as TriggerAuthoringModuleAsset;
            var owner = module != null ? module.Project : null;
            var moduleLookup = module != null ? BindModuleDiagnostic(module, original.DetailPath, expandedNodePath) : null;
            var template = original.Asset as TriggerAuthoringTemplateAsset;
            var templateMatches = template != null ? BindTemplateDiagnostic(template, original.DetailPath) : null;
            var blackboard = original.Asset as TriggerGlobalBlackboardCatalogAsset;
            var key = blackboard != null && original.ItemIndex >= 0 ? blackboard.Keys[original.ItemIndex] : null;

            return () =>
            {
                if (project == null || original.Asset == null) return null;
                var current = Resolve(project, path);
                if (current.Asset != original.Asset || current.ItemIndex != original.ItemIndex) return null;
                if (module != null) return module.Project == owner ? moduleLookup() : null;
                if (templateMatches != null && !templateMatches()) return null;
                if (blackboard != null && original.ItemIndex >= 0 &&
                    !ReferenceEquals(key, blackboard.Keys[original.ItemIndex])) return null;
                return original;
            };
        }

        /// <summary>
        /// 绑定模板自身的诊断位置，避免列表重排或替换后跳到错误的源码条目。
        /// </summary>
        internal static Func<bool> BindTemplateDiagnostic(TriggerAuthoringTemplateAsset asset, string path)
        {
            var checks = new List<Func<bool>>();
            var owner = asset.Project;
            var source = BindReference(checks, () => asset.Template);
            path = NormalizeTemplatePath(path);
            if (source != null)
            {
                var id = source.TemplateId;
                var version = source.TemplateVersion;
                checks.Add(() => source.TemplateId == id && source.TemplateVersion == version);
                if (TryReadSection(path, "condition", out var condition))
                    BindNode(checks, () => source.Definition?.Condition, condition, TriggerNodeKind.Condition, null);
                else if (TryReadSection(path, "actions", out var actions))
                    BindNode(checks, () => source.Definition?.Actions, actions, TriggerNodeKind.Action, null);
                else if (IsDetailAt(path, "parameters"))
                {
                    var parameter = BindReference(checks, () => ReadTemplateParameter(source.Parameters, path));
                    if (parameter != null)
                    {
                        var name = parameter.Name;
                        var type = parameter.Type;
                        checks.Add(() => parameter.Name == name && parameter.Type == type);
                    }
                }
            }
            return () => asset != null && asset.Project == owner && MatchesBoundPath(checks);
        }

        private static TriggerAuthoringTemplateParameterData ReadTemplateParameter(
            IReadOnlyList<TriggerAuthoringTemplateParameterData> items, string path)
        {
            if (TryReadItem(path, "parameters[", out var index, out _)) return ItemAt(items, index);
            if (items == null) return null;
            var best = 0;
            TriggerAuthoringTemplateParameterData match = null;
            foreach (var item in items)
            {
                if (string.IsNullOrEmpty(item?.Name)) continue;
                var candidate = "parameters." + item.Name;
                if (candidate.Length <= best || !IsDetailAt(path, candidate)) continue;
                match = item;
                best = candidate.Length;
            }
            return match;
        }

        /// <summary>
        /// 绑定规则和源码路径上的节点、参数或对象字段。只检查该路径，不比较无关分支。
        /// </summary>
        internal static Func<bool> BindModuleRule(TriggerAuthoringModuleAsset module, string path)
        {
            var lookup = BindModuleDiagnostic(module, path, false);
            return () => lookup().HasValue;
        }

        /// <summary>
        /// 从模块诊断绑定可编辑位置；只对明确来自展开树的路径追踪模板和分组引用。
        /// </summary>
        internal static Func<TriggerAuthoringProjectDiagnosticLocation?> BindModuleDiagnostic(
            TriggerAuthoringModuleAsset module, string path, bool expandedNodePath)
        {
            var data = module.Module;
            var checks = new List<Func<bool>>();
            var trace = new ExpandedNodeTrace(module, path);
            if (TryReadItem(path, "module.triggers[", out var index, out var detail))
            {
                var rule = BindReference(checks, () => ItemAt(data?.Triggers, index));
                if (rule != null)
                {
                    var id = rule.Id;
                    checks.Add(() => rule.Id == id);
                    if (TryReadSection(detail, "actions", out var actions))
                        BindRuleNode(checks, trace, rule, TriggerNodeKind.Action, actions, expandedNodePath);
                    else if (TryReadSection(detail, "condition", out var condition))
                        BindRuleNode(checks, trace, rule, TriggerNodeKind.Condition, condition, expandedNodePath);
                    else if (TryReadSection(detail, "template.asset.definition", out var definitionPath))
                    {
                        var definition = BindTemplateDefinition(checks, trace, rule, definitionPath);
                        if (definition != null && TryReadSection(definitionPath, "actions", out var actionPath))
                            BindNode(checks, () => definition.Actions, actionPath, TriggerNodeKind.Action, null);
                        else if (definition != null && TryReadSection(definitionPath, "condition", out var conditionPath))
                            BindNode(checks, () => definition.Condition, conditionPath, TriggerNodeKind.Condition, null);
                    }
                    else if (TryReadSection(detail, "template", out var templatePath))
                    {
                        var template = BindReference(checks, () => rule.Template);
                        if (template != null) BindArgument(checks, () => template.Bindings, "bindings", templatePath);
                    }
                }
            }
            else if (TryReadGroup(path, out var groupKind, out var groupIndex, out var groupPath))
            {
                var group = BindReference(checks, () => ItemAt(Groups(data, groupKind), groupIndex));
                if (group != null)
                {
                    var id = group.Id;
                    checks.Add(() => group.Id == id);
                    if (TryReadSection(groupPath, "root", out var rootPath))
                        BindNode(checks, () => group.Root, rootPath, groupKind, expandedNodePath ? trace : null);
                }
            }

            var location = trace.Location;
            return () => module != null && location.Asset != null && ReferenceEquals(module.Module, data) && MatchesBoundPath(checks)
                ? location : (TriggerAuthoringProjectDiagnosticLocation?)null;
        }

        private static void BindRuleNode(List<Func<bool>> checks, ExpandedNodeTrace trace, TriggerDefinitionData rule,
            TriggerNodeKind kind, string path, bool expanded)
        {
            var definition = expanded
                ? BindTemplateDefinition(checks, trace, rule, JoinPath(kind == TriggerNodeKind.Condition ? "condition" : "actions", path)) ?? rule
                : rule;
            BindNode(checks, () => kind == TriggerNodeKind.Condition ? definition?.Condition : definition?.Actions,
                path, kind, expanded ? trace : null);
        }

        private static TriggerDefinitionData BindTemplateDefinition(List<Func<bool>> checks, ExpandedNodeTrace trace,
            TriggerDefinitionData rule, string path)
        {
            var reference = BindReference(checks, () => rule.Template);
            if (reference == null) return null;
            var id = reference.TemplateId;
            var version = reference.Version;
            checks.Add(() => reference.TemplateId == id && reference.Version == version);
            var asset = BindReference(checks, () => FindTemplate(trace.Module.Project, id));
            if (asset == null) return null;
            var source = BindReference(checks, () => asset.Template);
            if (source == null) return null;
            var sourceVersion = source.TemplateVersion;
            checks.Add(() => source.TemplateVersion == sourceVersion);
            trace.SetLocation(asset, path);
            return BindReference(checks, () => source.Definition);
        }

        private static TriggerAuthoringTemplateAsset FindTemplate(TriggerAuthoringProjectAsset project, string id)
        {
            if (project == null || project.TemplateCatalog == null || string.IsNullOrWhiteSpace(id)) return null;
            var items = project.TemplateCatalog.Templates;
            TriggerAuthoringTemplateAsset match = null;
            if (items == null) return null;
            foreach (var candidate in items)
            {
                if (candidate == null || candidate.Template?.TemplateId != id) continue;
                if (match != null) return null;
                match = candidate;
            }
            return match;
        }

        private static void BindNode(List<Func<bool>> checks, Func<TriggerNodeData> read, string path,
            TriggerNodeKind kind, ExpandedNodeTrace trace)
        {
            var node = BindReference(checks, read);
            if (node == null) return;

            var originalKind = node.Kind;
            var type = node.Type;
            var groupId = node.GroupReference;
            checks.Add(() => node.Kind == originalKind && node.Type == type && node.GroupReference == groupId);
            if (trace != null)
            {
                var enabled = node.Enabled;
                checks.Add(() => node.Enabled == enabled);
                if (enabled && !string.IsNullOrWhiteSpace(groupId))
                {
                    trace.FollowGroup(checks, kind, groupId, path);
                    return;
                }
            }

            if (TryReadItem(path, "children[", out var childIndex, out var childPath))
                BindNode(checks, () => ItemAt(node.Children, childIndex), childPath, kind, trace);
            else if (TryReadItem(path, "elseChildren[", out var elseIndex, out var elsePath))
                BindNode(checks, () => ItemAt(node.ElseChildren, elseIndex), elsePath, kind, trace);
            else if (TryReadSection(path, "condition", out var conditionPath))
                BindNode(checks, () => node.Condition, conditionPath, TriggerNodeKind.Condition, trace);
            else
                BindArgument(checks, () => node.Arguments, "arguments", path);
        }

        private sealed class ExpandedNodeTrace
        {
            private readonly HashSet<TriggerNodeGroupData> _visited = new HashSet<TriggerNodeGroupData>();
            internal readonly TriggerAuthoringModuleAsset Module;
            internal TriggerAuthoringProjectDiagnosticLocation Location { get; private set; }

            internal ExpandedNodeTrace(TriggerAuthoringModuleAsset module, string path)
            {
                Module = module;
                SetLocation(module, path);
            }

            internal void SetLocation(UnityEngine.Object asset, string path) =>
                Location = new TriggerAuthoringProjectDiagnosticLocation(asset, path);

            internal void FollowGroup(List<Func<bool>> checks, TriggerNodeKind kind, string id, string path)
            {
                var groupIndex = FindGroupIndex(Module.Module, kind, id);
                if (groupIndex < 0) return;
                var group = BindReference(checks, () => ItemAt(Groups(Module.Module, kind), groupIndex));
                checks.Add(() => FindGroupIndex(Module.Module, kind, id) == groupIndex);
                if (!_visited.Add(group)) return;
                SetLocation(Module, JoinPath($"{GroupPrefix(kind)}{groupIndex}].root", path));
                BindNode(checks, () => group.Root, path, kind, this);
            }
        }

        private static int FindGroupIndex(TriggerAuthoringModuleData module, TriggerNodeKind kind, string id)
        {
            var groups = Groups(module, kind);
            var found = -1;
            if (groups == null) return found;
            for (var index = 0; index < groups.Count; index++)
            {
                if (groups[index]?.Id != id) continue;
                if (found >= 0) return -1;
                found = index;
            }
            return found;
        }

        private static IReadOnlyList<TriggerNodeGroupData> Groups(TriggerAuthoringModuleData module, TriggerNodeKind kind) =>
            kind == TriggerNodeKind.Condition ? module?.ConditionGroups : module?.ActionGroups;

        private static string GroupPrefix(TriggerNodeKind kind) =>
            kind == TriggerNodeKind.Condition ? "module.conditionGroups[" : "module.actionGroups[";

        /// <summary>
        /// 识别模块分组位置，返回分组类型、列表索引和相对字段路径。
        /// </summary>
        internal static bool TryReadGroup(string path, out TriggerNodeKind kind, out int index, out string detail)
        {
            kind = TriggerNodeKind.Condition;
            if (TryReadItem(path, GroupPrefix(kind), out index, out detail)) return true;
            kind = TriggerNodeKind.Action;
            return TryReadItem(path, GroupPrefix(kind), out index, out detail);
        }

        private static string JoinPath(string root, string detail) => string.IsNullOrEmpty(detail) ? root : root + "." + detail;

        private static void BindArgument(List<Func<bool>> checks, Func<IReadOnlyList<TriggerArgumentData>> read,
            string section, string path)
        {
            TriggerArgumentData argument;
            string detail;
            if (TryReadItem(path, section + "[", out var index, out detail))
                argument = BindReference(checks, () => ItemAt(read(), index));
            else if (TryReadSection(path, section, out var named) && !string.IsNullOrEmpty(named))
            {
                var separator = named.IndexOf('.');
                var name = separator < 0 ? named : named.Substring(0, separator);
                detail = separator < 0 ? null : named.Substring(separator + 1);
                argument = BindReference(checks, () => TriggerAuthoringArgumentPathResolver.FindField(read(), name));
            }
            else return;

            if (argument == null) return;
            var originalName = argument.Name;
            checks.Add(() => argument.Name == originalName);
            if (detail == "name") return;

            var value = BindReference(checks, () => argument.Value);
            if (value == null) return;
            if (TryReadSection(detail, "value", out var valuePath)) detail = valuePath;
            BindArgument(checks, () => value.Fields, "fields", detail);
        }

        private static T BindReference<T>(List<Func<bool>> checks, Func<T> read) where T : class
        {
            var original = read();
            checks.Add(() => ReferenceEquals(original, read()));
            return original;
        }

        private static bool MatchesBoundPath(List<Func<bool>> checks)
        {
            foreach (var matches in checks)
                if (!matches()) return false;
            return true;
        }

        private static bool TryReadSection(string path, string section, out string detail)
        {
            detail = null;
            if (string.Equals(path, section, StringComparison.Ordinal)) return true;
            if (path == null || !path.StartsWith(section + ".", StringComparison.Ordinal)) return false;
            detail = path.Substring(section.Length + 1);
            return true;
        }

        private static T ItemAt<T>(IReadOnlyList<T> items, int index) where T : class =>
            items != null && index < items.Count ? items[index] : null;

        internal static TriggerAuthoringProjectDiagnosticLocation Resolve(TriggerAuthoringProjectAsset project, string path)
        {
            if (project == null || string.IsNullOrEmpty(path)) return new TriggerAuthoringProjectDiagnosticLocation(project);

            if (TryReadItem(path, "project.modules[", out var moduleIndex, out var modulePath) &&
                moduleIndex < project.Modules.Count && project.Modules[moduleIndex] != null)
            {
                if (modulePath != null && modulePath.StartsWith("triggers[", StringComparison.Ordinal))
                    modulePath = "module." + modulePath;
                return new TriggerAuthoringProjectDiagnosticLocation(project.Modules[moduleIndex], modulePath);
            }

            var templates = project.TemplateCatalog;
            if (templates != null && TryReadItem(path, "project.templates[", out var templateIndex, out var templatePath) &&
                templates.Templates != null && templateIndex < templates.Templates.Count)
            {
                var template = templates.Templates[templateIndex];
                return template != null
                    ? new TriggerAuthoringProjectDiagnosticLocation(template, NormalizeTemplatePath(templatePath))
                    : new TriggerAuthoringProjectDiagnosticLocation(templates, path, templateIndex);
            }
            if (templates != null && (IsSection(path, "project.templates") || IsSection(path, "project.templateCatalog")))
                return new TriggerAuthoringProjectDiagnosticLocation(templates);

            var blackboard = project.GlobalBlackboardCatalog;
            if (blackboard != null && IsSection(path, "project.globalBlackboardCatalog"))
            {
                if (TryReadItem(path, "project.globalBlackboardCatalog.keys[", out var keyIndex, out _) &&
                    blackboard.Keys != null && keyIndex < blackboard.Keys.Count)
                    return new TriggerAuthoringProjectDiagnosticLocation(blackboard, path, keyIndex);
                return new TriggerAuthoringProjectDiagnosticLocation(blackboard);
            }
            if (project.EventCatalog != null && IsSection(path, "project.eventCatalog"))
                return new TriggerAuthoringProjectDiagnosticLocation(project.EventCatalog);
            return new TriggerAuthoringProjectDiagnosticLocation(project);
        }

        /// <summary>
        /// 统一模板校验与展开树诊断的位置；不改变对用户显示的原始诊断路径。
        /// </summary>
        internal static string NormalizeTemplatePath(string path)
        {
            if (TryReadSection(path, "template.definition", out var definition))
                return TryReadSection(definition, "actions", out _) || TryReadSection(definition, "condition", out _)
                    ? definition : JoinPath("definition", definition);
            return TryReadSection(path, "template", out var detail) && !string.IsNullOrEmpty(detail) ? detail : path;
        }

        /// <summary>
        /// 判断诊断是否落在指定位置，按字段或列表的路径段边界匹配。
        /// </summary>
        internal static bool IsDetailAt(string path, string section) => !string.IsNullOrEmpty(path) && IsSection(path, section);

        internal static bool TryReadItem(string path, string prefix, out int index, out string detailPath)
        {
            index = -1;
            detailPath = null;
            if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var end = path.IndexOf(']', prefix.Length);
            if (end <= prefix.Length || !int.TryParse(path.Substring(prefix.Length, end - prefix.Length), out index) || index < 0)
                return false;
            if (end + 1 == path.Length) return true;
            if (path[end + 1] != '.') return false;
            detailPath = path.Substring(end + 2);
            return true;
        }

        internal static bool MatchesArgument(string diagnosticPath, string nodePath, int argumentIndex, string argumentName)
        {
            if (string.IsNullOrEmpty(diagnosticPath) || string.IsNullOrEmpty(nodePath)) return false;
            var arguments = nodePath + ".arguments";
            return (argumentIndex >= 0 && IsSection(diagnosticPath, $"{arguments}[{argumentIndex}]")) ||
                   (!string.IsNullOrEmpty(argumentName) && IsSection(diagnosticPath, arguments + "." + argumentName));
        }

        private static bool IsSection(string path, string section) =>
            string.Equals(path, section, StringComparison.Ordinal) ||
            path.StartsWith(section + ".", StringComparison.Ordinal) || path.StartsWith(section + "[", StringComparison.Ordinal);
    }
}
#endif

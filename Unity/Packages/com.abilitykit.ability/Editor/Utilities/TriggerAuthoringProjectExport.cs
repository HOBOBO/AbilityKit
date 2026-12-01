#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor.Windows;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Utilities
{
    internal sealed class TriggerAuthoringProjectExportResult
    {
        public bool Success;
        public readonly List<string> ExportedFiles = new List<string>();
        public readonly List<TriggerAuthoringDiagnostic> Diagnostics = new List<TriggerAuthoringDiagnostic>();
        public int ModuleCount;

        public string BuildMessage()
        {
            if (Success)
            {
                return $"已为 {ModuleCount} 个模块导出 {ExportedFiles.Count} 个 Runtime Plan 文件：'{string.Join("', '", ExportedFiles.ToArray())}'。";
            }

            var builder = new StringBuilder("项目运行时导出失败：");
            for (var i = 0; i < Diagnostics.Count; i++)
            {
                builder.AppendLine();
                builder.Append(Diagnostics[i].Code).Append(' ').Append(Diagnostics[i].Path).Append(": ")
                    .Append(Diagnostics[i].Message);
            }
            if (ExportedFiles.Count > 0)
                builder.AppendLine().Append(BuildWrittenFilesMessage());
            return builder.ToString();
        }

        /// <summary>
        /// 描述失败前的写入副作用，供日志和工作台共用。
        /// </summary>
        internal string BuildWrittenFilesMessage() => ExportedFiles.Count == 0
            ? "未写入任何运行时计划。"
            : "失败前已写入（不会自动回滚）：" + Environment.NewLine + string.Join(Environment.NewLine, ExportedFiles);
    }

    /// <summary>
    /// 一次导出预检中的模块、绝对输出路径和文件存在状态。
    /// </summary>
    internal readonly struct TriggerAuthoringProjectExportTarget
    {
        internal readonly TriggerAuthoringModuleAsset Module;
        internal readonly int ModuleIndex;
        internal readonly string Path;
        internal readonly bool OverwritesFile;
        internal string DiagnosticPath => $"project.modules[{ModuleIndex}]";

        internal TriggerAuthoringProjectExportTarget(TriggerAuthoringModuleAsset module, int moduleIndex, string path, bool overwritesFile)
        {
            Module = module;
            ModuleIndex = moduleIndex;
            Path = path;
            OverwritesFile = overwritesFile;
        }
    }

    /// <summary>
    /// 只记录项目与输出目标，不包含编译或业务校验结果。
    /// </summary>
    internal sealed class TriggerAuthoringProjectExportPreview
    {
        internal TriggerAuthoringProjectAsset Project { get; }
        internal string OutputRoot { get; }
        internal IReadOnlyList<TriggerAuthoringProjectExportTarget> Targets { get; }
        internal IReadOnlyList<TriggerAuthoringDiagnostic> Diagnostics { get; }
        internal bool CanConfirm => !TriggerAuthoringValidator.HasErrors(Diagnostics);

        internal TriggerAuthoringProjectExportPreview(TriggerAuthoringProjectAsset project, string outputRoot,
            List<TriggerAuthoringProjectExportTarget> targets, List<TriggerAuthoringDiagnostic> diagnostics)
        {
            Project = project;
            OutputRoot = outputRoot;
            Targets = targets.AsReadOnly();
            Diagnostics = diagnostics.AsReadOnly();
        }
    }

    /// <summary>
    /// 项目级 Runtime Plan 一键导出：先跑完整构建门禁校验（含跨模块聚合再加载），
    /// 全部通过后按模块逐一原子写出 {moduleId}.runtime.json 到项目的 RuntimeOutputRoot。
    /// 输出目录与 SourceJsonPath 同一约定：相对路径基于 Unity 工程根解析。
    /// </summary>
    internal static class TriggerAuthoringProjectExport
    {
        /// <summary>
        /// 无交互导出入口，同样先预检路径、再校验项目，通过后才写入。
        /// </summary>
        public static TriggerAuthoringProjectExportResult ExportAll(TriggerAuthoringProjectAsset project)
            => Export(Preview(project));

        /// <summary>
        /// 只根据模块标识和文件系统占用状态列出输出目标，不触发项目校验或读取文件内容。
        /// </summary>
        internal static TriggerAuthoringProjectExportPreview Preview(TriggerAuthoringProjectAsset project)
        {
            var targets = new List<TriggerAuthoringProjectExportTarget>();
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            if (project == null)
            {
                diagnostics.Add(Error("TRG3100", "project", "触发器项目为空。"));
                return new TriggerAuthoringProjectExportPreview(project, null, targets, diagnostics);
            }

            const string rootPath = "project.runtimeOutputRoot";
            string root;
            try
            {
                root = ResolveOutputRoot(project.RuntimeOutputRoot);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                diagnostics.Add(Error("TRG3102", rootPath, "无效的运行时输出根目录：" + ex.Message));
                return new TriggerAuthoringProjectExportPreview(project, null, targets, diagnostics);
            }

            if (string.IsNullOrWhiteSpace(root))
            {
                diagnostics.Add(Error("TRG3101", rootPath, "项目尚未配置运行时输出根目录。"));
                return new TriggerAuthoringProjectExportPreview(project, root, targets, diagnostics);
            }
            if (FindBlockingFile(root) is string blockingFile)
            {
                diagnostics.Add(Error("TRG3104", rootPath, $"输出目录被同路径文件占用：{blockingFile}"));
                return new TriggerAuthoringProjectExportPreview(project, root, targets, diagnostics);
            }

            var owners = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < project.Modules.Count; i++)
            {
                var module = project.Modules[i];
                if (module == null) continue;
                var moduleId = module.Module != null ? module.Module.ModuleId : null;
                var fileName = (string.IsNullOrWhiteSpace(moduleId) ? module.name : moduleId) + ".runtime.json";
                var path = Path.Combine(root, SanitizeFileName(fileName));
                var target = new TriggerAuthoringProjectExportTarget(module, i, path, File.Exists(path));
                if (owners.TryGetValue(path, out var first))
                    diagnostics.Add(Error("TRG3103", target.DiagnosticPath,
                        $"与第 {first + 1} 个模块的输出文件名冲突（忽略大小写）：{path}"));
                else
                    owners.Add(path, i);
                if (Directory.Exists(path))
                    diagnostics.Add(Error("TRG3104", target.DiagnosticPath, $"输出文件路径被同名目录占用：{path}"));
                targets.Add(target);
            }
            if (targets.Count == 0)
                diagnostics.Add(Error("TRG3107", "project.modules", "项目没有可预览的导出模块。"));
            return new TriggerAuthoringProjectExportPreview(project, root, targets, diagnostics);
        }

        /// <summary>
        /// 确认后校验当前项目并重检目标，全部通过才逐模块写入；单文件原子写入，整批不回滚。
        /// </summary>
        internal static TriggerAuthoringProjectExportResult Export(TriggerAuthoringProjectExportPreview preview)
        {
            var result = new TriggerAuthoringProjectExportResult();
            result.Diagnostics.AddRange(preview.Diagnostics);
            if (!preview.CanConfirm) return result;

            var validation = TriggerAuthoringProjectValidator.Validate(preview.Project);
            result.ModuleCount = validation.ModuleCount;
            result.Diagnostics.AddRange(validation.Diagnostics);
            if (!validation.Success) return result;

            var current = Preview(preview.Project);
            if (!MatchesConfirmedTargets(preview, current))
            {
                result.Diagnostics.Add(Error("TRG3105", "project.runtimeOutputRoot",
                    "预览后导出模块、目标路径或覆盖状态已变化，请重新预览。"));
                result.Diagnostics.AddRange(current.Diagnostics);
                return result;
            }

            foreach (var target in preview.Targets)
            {
                try
                {
                    var compile = TriggerAuthoringRuntimeExporter.Export(target.Module, target.Path);
                    if (!compile.Success)
                    {
                        foreach (var diagnostic in compile.Diagnostics)
                            result.Diagnostics.Add(diagnostic.WithPath(
                                string.IsNullOrEmpty(diagnostic.Path) ? target.DiagnosticPath : target.DiagnosticPath + "." + diagnostic.Path));
                        return result;
                    }
                    result.ExportedFiles.Add(target.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    result.Diagnostics.Add(Error("TRG3106", target.DiagnosticPath, $"无法写入运行时计划“{target.Path}”：{ex.Message}"));
                    return result;
                }
            }
            result.Success = true;
            AssetDatabase.Refresh();
            return result;
        }

        private static bool MatchesConfirmedTargets(TriggerAuthoringProjectExportPreview confirmed,
            TriggerAuthoringProjectExportPreview current)
        {
            if (!current.CanConfirm || !string.Equals(confirmed.OutputRoot, current.OutputRoot, StringComparison.Ordinal)
                || confirmed.Targets.Count != current.Targets.Count)
                return false;

            for (var index = 0; index < confirmed.Targets.Count; index++)
            {
                var expected = confirmed.Targets[index];
                var actual = current.Targets[index];
                if (expected.Module != actual.Module || expected.ModuleIndex != actual.ModuleIndex
                    || expected.OverwritesFile != actual.OverwritesFile
                    || !string.Equals(expected.Path, actual.Path, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static TriggerAuthoringDiagnostic Error(string code, string path, string message) =>
            new TriggerAuthoringDiagnostic(code, TriggerAuthoringDiagnosticSeverity.Error, path, message);

        private static string FindBlockingFile(string root)
        {
            for (var directory = new DirectoryInfo(root); directory != null; directory = directory.Parent)
            {
                var path = directory.FullName;
                if (Directory.Exists(path)) return null;
                if (File.Exists(path)) return path;
            }
            return null;
        }

        public static string ResolveOutputRoot(string configuredRoot)
        {
            if (string.IsNullOrWhiteSpace(configuredRoot)) return string.Empty;
            if (Path.IsPathRooted(configuredRoot)) return Path.GetFullPath(configuredRoot);
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            return Path.GetFullPath(Path.Combine(projectRoot, configuredRoot));
        }

        private static string SanitizeFileName(string fileName)
        {
            var builder = new StringBuilder(fileName.Length);
            var invalid = Path.GetInvalidFileNameChars();
            for (var i = 0; i < fileName.Length; i++)
            {
                var c = fileName[i];
                var invalidChar = false;
                for (var k = 0; k < invalid.Length; k++)
                {
                    if (invalid[k] != c) continue;
                    invalidChar = true;
                    break;
                }
                builder.Append(invalidChar ? '_' : c);
            }
            return builder.ToString();
        }
    }

    /// <summary>
    /// 工作台、Inspector 和资产菜单共用的项目运行时导出确认窗口。
    /// </summary>
    internal sealed class TriggerAuthoringProjectExportPreviewWindow : EditorWindow
    {
        private TriggerAuthoringProjectExportPreview _preview;
        private Vector2 _scroll;
        private bool _confirmed;
        private bool _showDiagnostics;

        /// <summary>
        /// 共享交互入口；交给工作台展示可定位的预检或导出诊断。
        /// </summary>
        internal static void Run(TriggerAuthoringProjectAsset project)
        {
            var preview = TriggerAuthoringProjectExport.Preview(project);
            var window = CreateInstance<TriggerAuthoringProjectExportPreviewWindow>();
            window._preview = preview;
            window.titleContent = new GUIContent("项目运行时导出预览");
            window.minSize = new Vector2(600f, 360f);
            var parent = EditorGUIUtility.GetMainWindowPosition();
            window.position = new Rect(parent.center - new Vector2(340f, 230f), new Vector2(680f, 460f));
            window.ShowModalUtility();
            if (window._showDiagnostics)
            {
                TriggerAuthoringWorkspaceWindow.ShowProjectExportFailure(project, preview.Diagnostics,
                    "导出预检未通过。未写入任何运行时计划。");
                return;
            }
            if (!window._confirmed) return;

            var result = TriggerAuthoringProjectExport.Export(preview);
            var message = result.BuildMessage();
            if (result.Success)
            {
                Debug.Log("[TriggerAuthoring] " + message, project);
                EditorUtility.DisplayDialog("项目运行时导出", message, "确定");
                return;
            }

            Debug.LogError("[TriggerAuthoring] " + message, project);
            TriggerAuthoringWorkspaceWindow.ShowProjectExportFailure(project, result.Diagnostics,
                "项目运行时导出失败。" + Environment.NewLine + result.BuildWrittenFilesMessage());
        }

        private void OnGUI()
        {
            if (_preview == null)
            {
                Close();
                return;
            }

            var overwriteCount = 0;
            foreach (var target in _preview.Targets)
                if (target.OverwritesFile) overwriteCount++;

            EditorGUILayout.LabelField("输出目录", EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(_preview.OutputRoot ?? "未配置", GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.LabelField($"新建 {_preview.Targets.Count - overwriteCount} 项，覆盖 {overwriteCount} 项");
            EditorGUILayout.HelpBox("预览只检查输出路径。确认后先校验项目，再逐文件写入；若写入中途失败，已写入文件不会自动回滚。", MessageType.Info);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var target in _preview.Targets)
            {
                var moduleName = target.Module != null ? target.Module.name : "模块已失效";
                EditorGUILayout.LabelField((target.OverwritesFile ? "覆盖 · " : "新建 · ") + moduleName, EditorStyles.boldLabel);
                EditorGUILayout.SelectableLabel(target.Path, EditorStyles.wordWrappedLabel,
                    GUILayout.MinHeight(EditorGUIUtility.singleLineHeight));
            }
            foreach (var diagnostic in _preview.Diagnostics)
            {
                var kind = diagnostic.Severity == TriggerAuthoringDiagnosticSeverity.Error ? MessageType.Error : MessageType.Warning;
                EditorGUILayout.HelpBox($"{diagnostic.Code} {diagnostic.Path}\n{diagnostic.Message}", kind);
            }
            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(_preview.CanConfirm ? "取消" : "关闭"))
                {
                    Close();
                    return;
                }
                if (_preview.CanConfirm && GUILayout.Button(overwriteCount > 0 ? "确认导出并覆盖" : "确认导出"))
                {
                    _confirmed = true;
                    Close();
                }
                else if (!_preview.CanConfirm && _preview.Project != null && GUILayout.Button("在工作台查看问题"))
                {
                    _showDiagnostics = true;
                    Close();
                }
            }
        }
    }
}
#endif

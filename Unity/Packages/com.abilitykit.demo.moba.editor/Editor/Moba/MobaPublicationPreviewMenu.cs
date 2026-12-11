using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从 Unity 调用现有 Luban 管线的只读预检，并打开本次中文报告。
    /// </summary>
    internal static class MobaPublicationPreviewMenu
    {
        private const string Menu = "Tools/AbilityKit/示例/MOBA/预检内容发布…";
        private const string ResultPrefix = "PUBLICATION_PREVIEW=";
        private static bool _running;

        [MenuItem(Menu, true)]
        internal static bool CanPreview() => !_running && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu)]
        internal static async void Preview()
        {
            if (!CanPreview()) return;
            _running = true;
            try
            {
                var repository = MobaExplainWorkbenchTools.FindRepository()
                    ?? throw new DirectoryNotFoundException("当前 Unity 工程找不到仓库中的 Luban 编辑源。");
                var python = EditorPrefs.GetString(MobaCharacterAnimationSync.PythonPreference, "python");
                var logs = Path.Combine(repository, "local", "Logs", "moba-publication-preview");
                var report = await Task.Run(() => Run(repository, python, logs));
                EditorUtility.OpenWithDefaultApp(report);
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("MOBA 内容发布预检", "无法打开报告：" + error.Message, "关闭");
            }
            finally { _running = false; }
        }

        private static string Run(string repository, string python, string logs)
        {
            Directory.CreateDirectory(logs);
            var log = Path.Combine(logs, $"unity-{Guid.NewGuid():N}.log");
            var info = new ProcessStartInfo
            {
                FileName = python,
                Arguments = "-X utf8 LubanConfig/Moba/export_pipeline.py --preview-publication",
                WorkingDirectory = repository,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var process = Process.Start(info);
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180000))
            {
                process.Kill();
                File.WriteAllText(log, "内容发布预检超时。", Encoding.UTF8);
                throw new TimeoutException(log);
            }
            Task.WaitAll(output, error);
            File.WriteAllText(log, output.Result + Environment.NewLine + error.Result, Encoding.UTF8);
            var line = output.Result.Split('\n').LastOrDefault(value => value.StartsWith(ResultPrefix, StringComparison.Ordinal));
            if (line == null) throw new InvalidOperationException(log);
            var report = Path.GetFullPath(line.Substring(ResultPrefix.Length).Trim());
            if (!report.StartsWith(Path.GetFullPath(logs) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(report) != "index.html" || !File.Exists(report))
                throw new InvalidOperationException(log);
            return report;
        }
    }
}

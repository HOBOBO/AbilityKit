using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 从 MOBA 示例菜单调用仓库的本机服务器启动器，不复制启动和健康检查流程。
    /// </summary>
    internal static class MobaLocalServerMenu
    {
        private const string ServerMenuRoot = MobaDemoSceneMenu.MenuRoot + "本地服务器/";
        private const string MenuPath = ServerMenuRoot + "启动本地服务器…";
        private const string KcpMenuPath = ServerMenuRoot + "启动本地服务器（含 KCP）…";
        private const string StatusPath = ServerMenuRoot + "查看本地服务器状态";
        private const string StopPath = ServerMenuRoot + "停止本地服务器…";
        private const string StartScript = "Server/Orleans/tools/start_abilitykit.ps1";
        private const string StopScript = "Server/Orleans/tools/stop_abilitykit.ps1";
        private const string Title = "MOBA 本地服务器";
        private static bool _starting;

        [MenuItem(MenuPath, true)]
        [MenuItem(KcpMenuPath, true)]
        [MenuItem(StatusPath, true)]
        [MenuItem(StopPath, true)]
        private static bool CanStart() => Application.platform == RuntimePlatform.WindowsEditor && !_starting;

        [MenuItem(StatusPath, priority = 21)]
        private static void ShowStatus() => ManageServerAsync(false);

        [MenuItem(StopPath, priority = 22)]
        private static void Stop() => ManageServerAsync(true);

        [Serializable]
        private sealed class ServerStatus
        {
            public string state;
            public int stopped;
            public int tcpPort;
            public int httpPort;
            public string ownedPorts;
            public string otherPorts;
            public string run;
        }

        private static async void ManageServerAsync(bool stop)
        {
            if (!CanStart()) return;
            var root = FindServerRepository();
            if (root == null) return;
            var serverDirectory = Path.Combine(root, "Server", "Orleans");
            var script = Path.Combine(root, StopScript);
            if (stop && !EditorUtility.DisplayDialog(Title,
                    "停止由本仓库编辑器启动的本地服务器？联机对局会断开；其他服务不会被结束。",
                    "停止服务器", "取消")) return;

            _starting = true;
            try
            {
                var action = stop ? "Stop" : "Status";
                var result = await Task.Run(() => RunProcess(script, serverDirectory, $"-EditorAction {action}"));
                if (result.ExitCode != 0) throw new InvalidOperationException(result.Errors);
                var status = JsonUtility.FromJson<ServerStatus>(result.Output.Trim());
                if (status == null || string.IsNullOrEmpty(status.state))
                    throw new InvalidOperationException("服务器脚本未返回有效状态。");
                var heading = status.state == "Ready" ? "正在运行 · 已就绪"
                    : status.state == "NotReady" ? "进程仍在 · 未通过健康检查"
                    : status.stopped > 0 ? "已停止本项目的服务器" : "本项目没有在运行的服务器";
                var message = $"{heading}\n游戏地址：127.0.0.1:{status.tcpPort}\n健康检查端口：{status.httpPort}";
                if (!string.IsNullOrEmpty(status.ownedPorts)) message += $"\n本项目监听端口：{status.ownedPorts}";
                if (!string.IsNullOrEmpty(status.otherPorts)) message += $"\n非本菜单管理的占用端口（不会停止）：{status.otherPorts}";
                if (!string.IsNullOrEmpty(status.run) && Directory.Exists(status.run)) ShowResult(message, status.run);
                else EditorUtility.DisplayDialog(Title, message, "关闭");
            }
            catch (Exception error)
            {
                Debug.LogError($"MOBA 本地服务器操作失败：{error.Message}");
                EditorUtility.DisplayDialog(Title, "服务器操作失败，请查看 Unity 控制台。", "关闭");
            }
            finally { _starting = false; }
        }

        [MenuItem(MenuPath, priority = 20)]
        private static void Start() => StartCore(false);

        [MenuItem(KcpMenuPath, priority = 20)]
        private static void StartWithKcp() => StartCore(true);

        private static async void StartCore(bool enableKcp)
        {
            if (!CanStart()) return;

            var root = FindServerRepository();
            if (root == null) return;
            var serverDirectory = Path.Combine(root, "Server", "Orleans");
            var script = Path.Combine(root, StartScript);

            var startChoice = EditorUtility.DisplayDialogComplex(Title,
                    "使用 dev 配置后台构建并启动 Host 和网关，需要 .NET 10 SDK。仅监听本机回环地址；如果端口已占用，不会结束现有进程。服务器不会随 Unity 自动退出。" +
                    "\n本地 GM 启用后，状态同步和结算帧同步训练均可在战斗中切英雄；帧同步不回滚到换角前。" +
                    (enableKcp ? "\n同时启用战斗 KCP：127.0.0.1:4000（UDP）。" : string.Empty),
                    "启动并启用 GM", "取消", "启动（不启用 GM）");
            if (startChoice == 1) return;
            var enableGm = startChoice == 0;

            var logs = Path.Combine(root, "local", "Logs", "moba-local-server",
                DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            _starting = true;
            try
            {
                Directory.CreateDirectory(logs);
                Debug.Log($"正在后台启动 MOBA 本地服务器。启动日志目录：{logs}");
                var exitCode = await Task.Run(() => Run(script, serverDirectory, logs, enableKcp, enableGm));
                var message = exitCode == 0
                    ? "启动器已通过网关 HTTP 健康端点及游戏 TCP 检查。联机地址以 dev 配置为准（默认 127.0.0.1:4000）。" +
                      (enableGm ? "\n已启用本地 MOBA GM。" : "\n未启用本地 MOBA GM。") +
                      (enableKcp ? "\n已配置 KCP；实际可用性以战斗订阅成功为准。" : string.Empty)
                    : $"服务器未通过启动检查（退出码 {exitCode}）。请查看日志，核对 SDK、端口及启动错误。";
                ShowResult(message, logs);
            }
            catch (Exception error)
            {
                Debug.LogError($"MOBA 本地服务器启动失败：{error.Message}");
                if (Directory.Exists(logs)) ShowResult("未能运行服务器启动器。请查看编辑器控制台和日志。", logs);
                else EditorUtility.DisplayDialog(Title, "未能创建日志目录，请查看编辑器控制台。", "关闭");
            }
            finally
            {
                _starting = false;
            }
        }

        private static string FindServerRepository()
        {
            var root = MobaEditorRepository.FindContaining(StartScript);
            if (root != null && File.Exists(Path.Combine(root, StopScript))) return root;
            EditorUtility.DisplayDialog(Title, "未找到完整的服务器脚本。请打开 AbilityKit 仓库的 Unity 工程，或让双开工程的 Packages 链接到该仓库。", "关闭");
            return null;
        }

        private static void ShowResult(string message, string logs)
        {
            if (EditorUtility.DisplayDialog(Title, $"{message}\n\n日志目录：\n{logs}", "打开日志目录", "关闭"))
                EditorUtility.RevealInFinder(logs);
        }

        private static int Run(string script, string serverDirectory, string logs, bool enableKcp, bool enableGm)
        {
            var result = RunProcess(script, serverDirectory,
                $"-Profile dev -NoCleanup -LoopbackOnly -HiddenWindows -LogRoot \"{logs}\"", enableKcp, enableGm);
            File.WriteAllText(Path.Combine(logs, "launcher.log"), result.Output + Environment.NewLine + result.Errors, Encoding.UTF8);
            return result.ExitCode;
        }

        private static (int ExitCode, string Output, string Errors) RunProcess(string script, string serverDirectory, string arguments,
            bool enableKcp = false, bool? enableGm = null)
        {
            var encoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = $"-NoProfile -NonInteractive -File \"{script}\" {arguments}",
                WorkingDirectory = serverDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = encoding,
                StandardErrorEncoding = encoding
            };
            if (enableGm.HasValue)
                info.EnvironmentVariables["AbilityKit__Moba__Gm__Enabled"] = enableGm.Value ? "true" : "false";
            if (enableKcp)
            {
                info.EnvironmentVariables["AbilityKit__Gateway__Kcp__Enabled"] = "true";
                info.EnvironmentVariables["AbilityKit__Gateway__Kcp__Host"] = "127.0.0.1";
                info.EnvironmentVariables["AbilityKit__Gateway__Kcp__Port"] = "4000";
            }
            using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 PowerShell。");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            Task.WaitAll(output, errors);
            return (process.ExitCode, output.Result, errors.Result);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Services;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.BattleScenario.Runner;

/// <summary>
/// 为编辑器的日常排查更新每个场景的最新证据，不写入批次历史。
/// </summary>
internal static class BattleScenarioLatestEvidence
{
    internal static int Run(string manifest, string outputDirectory, string receipt)
    {
        var paths = JsonConvert.DeserializeObject<string[]>(File.ReadAllText(manifest));
        if (paths == null || paths.Length == 0) throw new InvalidDataException("未选择 Battle Scenario。");
        var files = paths.Select(path =>
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                !string.Equals(Path.GetExtension(path), ".battlescenario", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(path)))
                throw new InvalidDataException("场景清单必须包含 .battlescenario 文件的绝对路径。");
            return Path.GetFullPath(path);
        }).ToArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
            if (!names.Add(Path.GetFileNameWithoutExtension(file)))
                throw new InvalidDataException("场景文件同名，不能在同一目录留证：" + Path.GetFileName(file));

        var output = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(output);
        if ((File.GetAttributes(output) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("证据目录不能是重解析点。");

        using var writer = new StreamWriter(new FileStream(receipt, FileMode.CreateNew));
        var results = new List<object>(files.Length);
        var hasFailure = false;
        foreach (var file in files)
        {
            var run = BattleScenarioBatchRunner.RunFile(file, captureEvidence: true);
            var outcome = run.Outcome;
            var status = outcome == null ? "error" : outcome.Summary == null && outcome.Prediction == null ? "no-assertions"
                : outcome.Result.Passed ? "passed" : "failed";
            var updated = false;
            var evidenceError = run.EvidenceError;
            if (run.Snapshot != null)
            {
                try
                {
                    var path = Path.Combine(output, Path.GetFileNameWithoutExtension(file) + ".json");
                    Publish(path, MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(run.Snapshot));
                    updated = true;
                    evidenceError = null;
                }
                catch (Exception error)
                {
                    evidenceError = error.Message;
                }
            }

            if (!updated) evidenceError ??= "本次运行没有可导出的诊断证据。";
            hasFailure |= !updated || status is "error" or "failed";
            results.Add(new { file, status, summary = outcome?.Result.Summary ?? run.Error, updated, evidenceError });
        }
        writer.Write(JsonConvert.SerializeObject(results));
        return hasFailure ? 2 : 0;
    }

    private static void Publish(string path, string json)
    {
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("不能覆盖重解析点：" + path);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ".writing-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

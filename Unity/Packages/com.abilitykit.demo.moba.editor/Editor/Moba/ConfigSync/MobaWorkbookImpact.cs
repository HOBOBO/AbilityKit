using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 读取只读发布预检生成的行级证据，输入不一致时不提供当前影响结论。
    /// </summary>
    internal sealed class MobaWorkbookImpact
    {
        private const string ReportFolder = "local/Logs/moba-publication-preview";
        internal string Status;
        internal string Page;
        internal DateTime GeneratedUtc;
        private JObject _data;

        internal bool IsCurrent => _data != null;

        internal static bool Supports(string table) => table == MobaTargetQueryWorkbook.TableId || table == MobaMotionGroupPreview.TableId;

        internal static MobaWorkbookImpact Read(string root)
        {
            var result = new MobaWorkbookImpact();
            try
            {
                var parent = Path.Combine(root, ReportFolder);
                var latest = Directory.Exists(parent) ? Directory.EnumerateDirectories(parent, "preview-*")
                    .Select(directory => new FileInfo(Path.Combine(directory, "index.html")))
                    .Where(file => file.Exists).OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault() : null;
                if (latest == null)
                {
                    result.Status = "尚无发布预检，请生成报告。";
                    return result;
                }

                result.Page = latest.FullName;
                result.GeneratedUtc = latest.LastWriteTimeUtc;
                var path = Path.Combine(latest.DirectoryName, "workbook-impact.json");
                if (!File.Exists(path))
                {
                    result.Status = "最近一次预检未生成可用的引用证据，请查看报告后重新预检。";
                    return result;
                }

                var data = JObject.Parse(File.ReadAllText(path));
                if (data.Value<int>("schema") != 1 || data["inputs"] is not JArray { Count: > 0 } inputs ||
                    data["uses"] is not JArray || data["unresolvedMotion"] is not JArray || data["versions"] is not JObject)
                    throw new InvalidDataException("预检摘要格式不受支持。");
                var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                using var sha = SHA256.Create();
                foreach (var input in inputs)
                {
                    var relative = input.Value<string>("path");
                    var file = Path.GetFullPath(Path.Combine(root, relative));
                    if (!file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("预检摘要路径越界。");
                    var actual = File.Exists(file) ? BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-", "") : null;
                    if (!string.Equals(actual, input.Value<string>("sha256"), StringComparison.OrdinalIgnoreCase))
                    {
                        result.Status = $"预检已过期：{Path.GetFileName(file)} 有变更。";
                        return result;
                    }
                }
                result._data = data;
                result.Status = "预检证据与已记录输入一致。";
            }
            catch (Exception error)
            {
                result.Status = $"无法核对预检证据：{error.Message}";
            }
            return result;
        }

        internal bool MatchesWorkbook(string relativePath, string digest) => _data?["inputs"]?.Any(input =>
            input.Value<string>("path") == relativePath && string.Equals(input.Value<string>("sha256"), digest, StringComparison.OrdinalIgnoreCase)) == true;

        internal Use[] Uses(string table, int id) => _data?["uses"]?.OfType<JObject>()
            .Where(row => row.Value<string>("table") == table && row.Value<int>("id") == id).Select(ReadUse).ToArray() ?? Array.Empty<Use>();

        internal Use[] UnresolvedMotion => _data?["unresolvedMotion"]?.OfType<JObject>().Select(ReadUse).ToArray() ?? Array.Empty<Use>();

        private static Use ReadUse(JObject row) => new Use(row.Value<string>("owner"), row.Value<int>("ownerId"),
            row.Value<string>("name"), row.Value<string>("field"), row.Value<string>("reason"));

        internal readonly struct Use
        {
            internal readonly string Owner;
            internal readonly int OwnerId;
            internal readonly string Name;
            internal readonly string Field;
            internal readonly string Reason;

            internal Use(string owner, int ownerId, string name, string field, string reason)
            {
                Owner = owner;
                OwnerId = ownerId;
                Name = name;
                Field = field;
                Reason = reason;
            }
        }

        internal string PublishedStatus(string table, int id)
        {
            var version = _data?["versions"]?[table];
            if (version?["publishedIds"] is not JArray published || version["changedIds"] is not JArray changed) return "无法比较发布 JSON";
            if (!published.Values<int>().Contains(id)) return "发布 JSON 中没有这条记录";
            return changed.Values<int>().Contains(id) ? "Excel 与发布 JSON 有差异" : "Excel 与发布 JSON 一致";
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.BehaviorTree.Authoring.Model;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
using AbilityKit.BehaviorTree.Serialization;

namespace AbilityKit.BehaviorTree.Authoring
{
    /// <summary>
    /// 表示一棵树在某个导出目标上的处理结果，或没有目标时的跳过结果。
    /// </summary>
    public enum ExportStatus
    {
        /// <summary>
        /// 目标 JSON 文件已创建或因内容变化而重写。
        /// </summary>
        Exported = 0,
        /// <summary>
        /// 目标文件内容与待导出内容一致，本次未重写。
        /// </summary>
        Unchanged = 1,
        /// <summary>
        /// 源文件读取、构建校验或目标写入失败，原因由报告条目携带。
        /// </summary>
        Error = 2,
        /// <summary>
        /// 未配置输出目录，跳过该树的构建导出和文件写入。
        /// </summary>
        SkippedNoTargets = 3,
    }

    /// <summary>
    /// 记录一棵树的某个导出目标及其结果；未配置目标时也可以记录单条跳过结果。
    /// </summary>
    public sealed class ExportReportEntry
    {
        /// <summary>
        /// 报告关联的树标识；清单级错误使用占位标识。
        /// </summary>
        public string TreeId { get; }
        /// <summary>
        /// 调用方配置的目标目录；没有具体目标时使用占位值，不一定是完整路径。
        /// </summary>
        public string Target { get; }
        /// <summary>
        /// 该条目的导出结果类别。
        /// </summary>
        public ExportStatus Status { get; }
        /// <summary>
        /// 补充信息：成功写入时记录文件路径，失败时记录原因，未变化时可以为空。
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// 组装导出报告条目；空消息归一为空字符串。
        /// </summary>
        public ExportReportEntry(string treeId, string target, ExportStatus status, string message)
        {
            TreeId = treeId;
            Target = target;
            Status = status;
            Message = message ?? "";
        }
    }

    /// <summary>
    /// 将行为树导出至指定目录，按树与目标记录结果；批次不提供整体事务或回滚。
    /// </summary>
    public static class ExportPipeline
    {
        /// <summary>
        /// 为每棵树生成一次运行时定义 JSON，并写到各目标。内容相同则保留原文件，校验失败则不写该树的目标文件。
        /// </summary>
        /// <param name="trees">待导出的树；键用于命名输出文件，值是创作文档。</param>
        /// <param name="exportTargetDirectories">目标目录列表；为空时为每棵树返回跳过记录。</param>
        /// <param name="registry">构建校验所用的节点注册中心。</param>
        /// <param name="repositoryRoot">解析相对目标目录的基准；空值使用当前工作目录。</param>
        /// <param name="resolverTrees">可选的子树解析文档集合，按文档内部树标识索引；未提供时使用待导出的树。</param>
        /// <returns>按输入树和目标顺序生成的结果；单个目标的读写失败不回滚已写入的其他文件。</returns>
        public static List<ExportReportEntry> ExportAll(
            IEnumerable<KeyValuePair<string, AuthoringSourceDocument>> trees,
            IReadOnlyList<string> exportTargetDirectories,
            NodeRegistry registry,
            string repositoryRoot,
            IEnumerable<KeyValuePair<string, AuthoringSourceDocument>>? resolverTrees = null)
        {
            if (trees == null) throw new ArgumentNullException(nameof(trees));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var root = string.IsNullOrEmpty(repositoryRoot)
                ? Directory.GetCurrentDirectory()
                : repositoryRoot;

            var report = new List<ExportReportEntry>();
            var targets = exportTargetDirectories ?? Array.Empty<string>();
            var materializedTrees = new List<KeyValuePair<string, AuthoringSourceDocument>>(trees);
            var resolverDocuments = resolverTrees == null
                ? materializedTrees
                : new List<KeyValuePair<string, AuthoringSourceDocument>>(resolverTrees);
            var resolver = new DocumentTreeDefinitionResolver(resolverDocuments);

            foreach (var pair in materializedTrees)
            {
                var treeId = pair.Key;
                var document = pair.Value;

                if (targets.Count == 0)
                {
                    report.Add(new ExportReportEntry(treeId, "<none>", ExportStatus.SkippedNoTargets,
                        "项目目录资产未配置导出目标。"));
                    continue;
                }

                var json = TreeExporter.Export(document, registry, out var errors, resolver);
                if (json == null)
                {
                    foreach (var target in targets)
                    {
                        report.Add(new ExportReportEntry(treeId, target, ExportStatus.Error,
                            string.Join("; ", errors)));
                    }
                    continue;
                }

                foreach (var target in targets)
                {
                    report.Add(ExportOne(treeId, json, target, root));
                }
            }

            return report;
        }

        private static ExportReportEntry ExportOne(string treeId, string json, string target, string repositoryRoot)
        {
            string directory;
            try
            {
                directory = ResolveDirectory(target, repositoryRoot);
                Directory.CreateDirectory(directory);
            }
            catch (Exception ex)
            {
                return new ExportReportEntry(treeId, target, ExportStatus.Error,
                    "目标目录无法创建: " + ex.Message);
            }

            var filePath = Path.Combine(directory, treeId + ".json");
            try
            {
                if (File.Exists(filePath))
                {
                    var existing = File.ReadAllText(filePath);
                    if (string.Equals(existing, json, StringComparison.Ordinal))
                    {
                        return new ExportReportEntry(treeId, target, ExportStatus.Unchanged, "");
                    }
                }

                File.WriteAllText(filePath, json);
                return new ExportReportEntry(treeId, target, ExportStatus.Exported, filePath);
            }
            catch (Exception ex)
            {
                return new ExportReportEntry(treeId, target, ExportStatus.Error,
                    "写盘失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 将绝对目录规范化，或以指定仓库根目录为基准解析相对目录；不创建目录，也不限制结果必须位于根目录内。
        /// </summary>
        /// <exception cref="ArgumentException">目标目录为空或只含空白。</exception>
        public static string ResolveDirectory(string target, string repositoryRoot)
        {
            if (string.IsNullOrWhiteSpace(target))
                throw new ArgumentException("导出目标目录不能为空。", nameof(target));
            return Path.IsPathRooted(target)
                ? Path.GetFullPath(target)
                : Path.GetFullPath(Path.Combine(repositoryRoot, target));
        }

        /// <summary>
        /// 按清单读取源 JSON，校验源文件内的树标识与清单匹配，再批量构建和导出。
        /// 缺失、无法加载或标识不匹配的源文件按配置目标记录错误；其余文档继续处理，并组成子树解析范围。
        /// </summary>
        public static List<ExportReportEntry> ExportProject(
            ProjectManifest manifest,
            NodeRegistry registry,
            string repositoryRoot)
        {
            if (manifest == null)
            {
                return new List<ExportReportEntry>
                {
                    new("<manifest>", "<none>", ExportStatus.Error, "项目清单为空。"),
                };
            }

            var sourceDirectory = ResolveDirectory(manifest.SourceDirectory, repositoryRoot);
            var report = new List<ExportReportEntry>();
            var documents = new List<KeyValuePair<string, AuthoringSourceDocument>>();
            foreach (var treeId in manifest.Trees)
            {
                var sourcePath = Path.Combine(sourceDirectory, treeId + ".json");
                if (!File.Exists(sourcePath))
                {
                    foreach (var target in manifest.ExportTargets)
                    {
                        report.Add(new ExportReportEntry(treeId, target, ExportStatus.Error,
                            "源文件不存在: " + sourcePath));
                    }
                    continue;
                }

                AuthoringSourceDocument document;
                try
                {
                    var sourceJson = File.ReadAllText(sourcePath);
                    document = manifest.SourceKind switch
                    {
                        SourceKind.AuthoringDocument => AuthoringJson.Load(sourceJson),
                        SourceKind.RuntimeDefinition => TreeExporter.Import(TreeJson.Load(sourceJson)),
                        _ => throw new InvalidOperationException($"不支持的行为树源类型: {manifest.SourceKind}."),
                    };
                }
                catch (Exception ex)
                {
                    foreach (var target in manifest.ExportTargets)
                    {
                        report.Add(new ExportReportEntry(treeId, target, ExportStatus.Error,
                            "源文件加载失败: " + ex.Message));
                    }
                    continue;
                }

                if (!string.Equals(document.Tree.TreeId, treeId, StringComparison.Ordinal))
                {
                    foreach (var target in manifest.ExportTargets)
                    {
                        report.Add(new ExportReportEntry(treeId, target, ExportStatus.Error,
                            $"清单 TreeId '{treeId}' 与源文档 TreeId '{document.Tree.TreeId}' 不一致。"));
                    }
                    continue;
                }

                documents.Add(new KeyValuePair<string, AuthoringSourceDocument>(treeId, document));
            }
            report.AddRange(ExportAll(
                documents,
                manifest.ExportTargets,
                registry,
                repositoryRoot));
            return report;
        }

        /// <summary>
        /// 从文档树标识建立子树解析索引；跳过空标识并保留首次遇到的同名定义。解析成功时返回定义的独立副本。
        /// </summary>
        private sealed class DocumentTreeDefinitionResolver : TreeDefinitionResolver
        {
            private readonly Dictionary<string, TreeDefinition> _definitions =
                new(StringComparer.Ordinal);

            public DocumentTreeDefinitionResolver(
                IEnumerable<KeyValuePair<string, AuthoringSourceDocument>> documents)
            {
                foreach (var pair in documents)
                {
                    var document = pair.Value;
                    if (document?.Tree == null) continue;
                    var treeId = document.Tree.TreeId;
                    if (string.IsNullOrWhiteSpace(treeId) || _definitions.ContainsKey(treeId)) continue;
                    _definitions.Add(treeId, TreeExporter.ToRuntimeDefinition(document));
                }
            }

            public bool TryResolve(string treeId, out TreeDefinition definition)
            {
                if (_definitions.TryGetValue(treeId, out var source))
                {
                    definition = source.DeepClone();
                    return true;
                }

                definition = null!;
                return false;
            }
        }

        /// <summary>
        /// 按序号比较检查树标识是否为空白或重复，返回所有发现的错误，不执行导出。
        /// </summary>
        public static List<string> ValidateUniqueTreeIds(IEnumerable<string> treeIds)
        {
            var errors = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var treeId in treeIds)
            {
                if (string.IsNullOrWhiteSpace(treeId))
                {
                    errors.Add("存在空 TreeId。");
                    continue;
                }
                if (!seen.Add(treeId))
                {
                    errors.Add($"TreeId '{treeId}' 重复注册。");
                }
            }
            return errors;
        }

        /// <summary>
        /// 对文本的 UTF-8 字节计算 SHA-256，返回带连字符的十六进制字符串；空引用按空字符串处理。
        /// </summary>
        public static string HashContent(string content)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(content ?? "")));
        }
    }

}

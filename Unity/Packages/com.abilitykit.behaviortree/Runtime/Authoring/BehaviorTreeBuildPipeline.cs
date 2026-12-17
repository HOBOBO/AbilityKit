#nullable enable

using System;
using System.Collections.Generic;
using AbilityKit.BehaviorTree.Authoring.Model;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Diagnostics;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Nodes;
using AbilityKit.BehaviorTree.Registry;

namespace AbilityKit.BehaviorTree.Authoring
{
    /// <summary>
    /// 保存行为树构建的源定义、可执行定义、子树来源映射以及分阶段诊断。
    /// </summary>
    public sealed class BehaviorTreeBuildResult
    {
        /// <summary>
        /// 用于导出的源定义副本，保留原始子树引用；不表示已通过校验。
        /// </summary>
        public TreeDefinition SourceDefinition { get; }
        /// <summary>
        /// 通过构建校验的定义；使用子树时已内联展开。构建有错误时为空。
        /// </summary>
        public TreeDefinition? CompiledDefinition { get; }
        /// <summary>
        /// 子树展开成功时保存的结果及来源映射；展开后校验失败时仍可保留此信息。
        /// </summary>
        public ExpansionResult? Expansion { get; }
        /// <summary>
        /// 构建过程中收集的结构化诊断，包括基础、展开后和可选的实例创建检查。
        /// </summary>
        public IReadOnlyList<ValidationDiagnostic> Diagnostics { get; }
        /// <summary>
        /// 已得到运行时定义且无错误诊断时为真。
        /// 如果关闭实例创建检查，成功不代表已运行节点工厂或初始化回调。
        /// </summary>
        public bool Success { get; }

        internal BehaviorTreeBuildResult(
            TreeDefinition sourceDefinition,
            TreeDefinition? compiledDefinition,
            ExpansionResult? expansion,
            IReadOnlyList<ValidationDiagnostic> diagnostics)
        {
            SourceDefinition = sourceDefinition;
            CompiledDefinition = compiledDefinition;
            Expansion = expansion;
            Diagnostics = diagnostics;
            Success = compiledDefinition != null && !ContainsErrors(diagnostics);
        }

        private static bool ContainsErrors(IReadOnlyList<ValidationDiagnostic> diagnostics)
        {
            foreach (var diagnostic in diagnostics)
            {
                if (diagnostic.Severity == ValidationSeverity.Error) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 统一执行基础校验、跨树展开、展开后校验和运行时可创建性检查。
    /// SourceDefinition 保留子树引用用于序列化，CompiledDefinition 用于执行与预览。
    /// </summary>
    public static class BehaviorTreeBuildPipeline
    {
        /// <summary>
        /// 源定义含子树引用，但调用方没有提供子树解析器时使用的诊断码。
        /// </summary>
        public const string MissingResolverCode = "BT0800";
        /// <summary>
        /// 子树引用展开失败时使用的诊断码，例如引用缺失、循环引用或黑板绑定冲突。
        /// </summary>
        public const string ExpansionFailedCode = "BT0801";
        /// <summary>
        /// 临时运行时实例创建失败时使用的诊断码，例如节点工厂或初始化回调抛出异常。
        /// </summary>
        public const string RuntimeCreationFailedCode = "BT0900";

        /// <summary>
        /// 从创作文档提取树定义，再执行与直接构建定义相同的检查，不使用布局或显示元数据。
        /// </summary>
        /// <param name="document">要构建的创作文档。</param>
        /// <param name="registry">提供节点描述及实例工厂的注册中心。</param>
        /// <param name="resolver">子树定义解析器；存在子树引用时必需。</param>
        /// <param name="verifyRuntimeCreation">是否额外创建并释放临时实例，以验证节点工厂和初始化，不启用或推进树。</param>
        public static BehaviorTreeBuildResult Build(
            AuthoringSourceDocument document,
            NodeRegistry registry,
            TreeDefinitionResolver? resolver = null,
            bool verifyRuntimeCreation = true)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return Build(TreeExporter.ToRuntimeDefinition(document), registry, resolver, verifyRuntimeCreation);
        }

        /// <summary>
        /// 复制源定义，先校验源树，再展开子树并校验展开所得定义。
        /// </summary>
        /// <param name="definition">待构建的源树定义；不会被原地修改。</param>
        /// <param name="registry">提供节点描述及实例工厂的注册中心。</param>
        /// <param name="resolver">子树定义解析器；存在子树引用时必需。</param>
        /// <param name="verifyRuntimeCreation">是否额外执行运行时实例创建检查，默认执行但不启动根节点。</param>
        /// <returns>返回源定义副本、可用的编译定义及诊断；有错误时不提供编译定义。</returns>
        public static BehaviorTreeBuildResult Build(
            TreeDefinition definition,
            NodeRegistry registry,
            TreeDefinitionResolver? resolver = null,
            bool verifyRuntimeCreation = true)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (registry == null) throw new ArgumentNullException(nameof(registry));

            var source = definition.DeepClone();
            var diagnostics = new List<ValidationDiagnostic>();
            AddDistinct(diagnostics, TreeValidator.ValidateDiagnostics(source, registry));
            if (HasErrors(diagnostics))
                return new BehaviorTreeBuildResult(source, null, null, diagnostics);

            TreeDefinition compiled = source.DeepClone();
            ExpansionResult? expansion = null;
            if (ContainsSubtree(source))
            {
                if (resolver == null)
                {
                    diagnostics.Add(new ValidationDiagnostic(
                        MissingResolverCode,
                        ValidationSeverity.Error,
                        "行为树包含子树引用，但当前构建入口没有提供子树解析上下文。",
                        FindFirstSubtreeNodeId(source)));
                    return new BehaviorTreeBuildResult(source, null, null, diagnostics);
                }

                try
                {
                    expansion = TreeCompiler.ExpandReferences(source, resolver, registry);
                    compiled = expansion.Definition;
                }
                catch (Exception ex)
                {
                    diagnostics.Add(new ValidationDiagnostic(
                        ExpansionFailedCode,
                        ValidationSeverity.Error,
                        "子树展开失败：" + (ex is SubtreeExpansionException
                            ? ex.Message : ReadExceptionMessage(ex)),
                        ex is SubtreeExpansionException subtreeError
                            && string.Equals(subtreeError.SourceTreeId, source.TreeId, StringComparison.Ordinal)
                            ? subtreeError.ReferenceNodeId
                            : ResolveMentionedNodeId(ex.Message, source)));
                    return new BehaviorTreeBuildResult(source, null, null, diagnostics);
                }
            }

            AddDistinct(diagnostics, TreeValidator.ValidateDiagnostics(compiled, registry));
            if (HasErrors(diagnostics))
                return new BehaviorTreeBuildResult(source, null, expansion, diagnostics);

            if (verifyRuntimeCreation)
            {
                TreeRuntime? runtime = null;
                try
                {
                    runtime = expansion == null
                        ? TreeRuntime.Create(compiled, registry)
                        : TreeRuntime.Create(expansion, registry);
                }
                catch (Exception ex)
                {
                    var compiledNodeId = ResolveMentionedNodeId(ex.Message, compiled);
                    var sourceNodeId = ResolveSourceNodeId(compiledNodeId, expansion);
                    diagnostics.Add(new ValidationDiagnostic(
                        RuntimeCreationFailedCode,
                        ValidationSeverity.Error,
                        "运行时节点创建失败：" + ReadExceptionMessage(ex),
                        sourceNodeId));
                }
                finally
                {
                    if (runtime != null)
                    {
                        try { runtime.Dispose(); }
                        catch (Exception)
                        {
                            /*
                             * 临时实例只用于检查能否创建，释放异常不改变构建诊断。
                             */
                        }
                    }
                }
            }

            return new BehaviorTreeBuildResult(
                source,
                HasErrors(diagnostics) ? null : compiled,
                expansion,
                diagnostics);
        }

        private static bool ContainsSubtree(TreeDefinition definition)
        {
            foreach (var node in definition.Nodes)
            {
                if (node.Type == BuiltInNodeTypes.Subtree) return true;
            }
            return false;
        }

        private static string? FindFirstSubtreeNodeId(TreeDefinition definition)
        {
            foreach (var node in definition.Nodes)
            {
                if (node.Type == BuiltInNodeTypes.Subtree) return node.Id;
            }
            return null;
        }

        private static string? ResolveMentionedNodeId(string? message, TreeDefinition definition)
        {
            if (string.IsNullOrEmpty(message)) return null;
            string? match = null;
            foreach (var node in definition.Nodes)
            {
                if (!string.IsNullOrEmpty(node.Id)
                    && message!.IndexOf("'" + node.Id + "'", StringComparison.Ordinal) >= 0
                    && (match == null || node.Id.Length > match.Length))
                {
                    match = node.Id;
                }
            }
            return match;
        }

        private static string? ResolveSourceNodeId(string? compiledNodeId, ExpansionResult? expansion)
        {
            if (compiledNodeId == null || expansion == null) return compiledNodeId;
            return expansion.NodeSourceNode.TryGetValue(compiledNodeId, out var sourceNodeId)
                ? sourceNodeId
                : compiledNodeId;
        }

        private static string ReadExceptionMessage(Exception exception)
        {
            var current = exception;
            while (current.InnerException != null) current = current.InnerException;
            return string.IsNullOrWhiteSpace(current.Message)
                ? current.GetType().Name
                : current.Message;
        }

        private static bool HasErrors(IReadOnlyList<ValidationDiagnostic> diagnostics)
        {
            foreach (var diagnostic in diagnostics)
            {
                if (diagnostic.Severity == ValidationSeverity.Error) return true;
            }
            return false;
        }

        private static void AddDistinct(
            List<ValidationDiagnostic> destination,
            IEnumerable<ValidationDiagnostic> source)
        {
            foreach (var candidate in source)
            {
                var duplicate = false;
                foreach (var existing in destination)
                {
                    if (existing.Code == candidate.Code
                        && existing.Message == candidate.Message
                        && existing.NodeId == candidate.NodeId
                        && existing.PropertyName == candidate.PropertyName
                        && existing.BlackboardKey == candidate.BlackboardKey)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (!duplicate) destination.Add(candidate);
            }
        }
    }
}

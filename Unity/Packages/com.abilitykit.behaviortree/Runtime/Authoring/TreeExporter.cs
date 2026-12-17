using System.Collections.Generic;
using AbilityKit.BehaviorTree.Authoring.Model;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Diagnostics;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
using AbilityKit.BehaviorTree.Serialization;

namespace AbilityKit.BehaviorTree.Authoring
{
    /// <summary>
    /// 负责在创作文档与运行时树定义之间转换，以及通过构建校验后生成导出 JSON。
    /// </summary>
    public static class TreeExporter
    {
        /// <summary>
        /// 深复制创作文档中的树定义，只提取运行时所需数据；保留子树引用，不触发校验。
        /// 文档或树为空时返回新的空定义。
        /// </summary>
        public static TreeDefinition ToRuntimeDefinition(AuthoringSourceDocument document)
        {
            if (document == null || document.Tree == null)
                return new TreeDefinition();

            return document.Tree.DeepClone();
        }

        /// <summary>
        /// 验证源树、子树展开结果及运行时可创建性。成功时输出保留子树引用的源定义 JSON，而不是展开后的定义。
        /// </summary>
        /// <param name="document">要导出的创作文档。</param>
        /// <param name="registry">用于结构校验及节点创建的注册中心。</param>
        /// <param name="errors">导出失败原因；构建诊断只包含错误级别，并附诊断码。</param>
        /// <param name="resolver">子树定义解析器；文档不含子树时可不提供。</param>
        /// <returns>成功时为运行时定义 JSON；文档为空或构建失败时为空。</returns>
        public static string? Export(
            AuthoringSourceDocument document,
            NodeRegistry registry,
            out List<string> errors,
            TreeDefinitionResolver? resolver = null)
        {
            if (document == null)
            {
                errors = new List<string> { "行为树编辑文档为空。" };
                return null;
            }

            var result = BehaviorTreeBuildPipeline.Build(document, registry, resolver);
            errors = new List<string>();
            foreach (var diagnostic in result.Diagnostics)
            {
                if (diagnostic.Severity == ValidationSeverity.Error)
                    errors.Add($"[{diagnostic.Code}] {diagnostic.Message}");
            }
            if (!result.Success) return null;

            return TreeJson.Save(result.SourceDefinition);
        }

        /// <summary>
        /// 深复制运行时定义，并为每个节点初始化布局和显示元数据。
        /// 可用的节点描述提供显示名，否则使用节点标识；定义为空时返回新的空文档。
        /// </summary>
        public static AuthoringSourceDocument Import(TreeDefinition definition, NodeRegistry? registry = null)
        {
            var document = new AuthoringSourceDocument();
            if (definition != null)
            {
                document.Tree = definition.DeepClone();
                foreach (var node in document.Tree.Nodes)
                {
                    document.Layout.Add(new NodeLayoutData { NodeId = node.Id });
                    var displayName = registry != null && registry.TryGetDescriptor(node.Type, out var descriptor)
                        ? descriptor.DisplayName
                        : node.Id;
                    document.NodeMetadata.Add(new AuthoringNodeMetadata
                    {
                        NodeId = node.Id,
                        DisplayName = displayName,
                    });
                }
            }
            return document;
        }
    }

}

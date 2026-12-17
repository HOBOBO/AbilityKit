using System.Collections.Generic;
using AbilityKit.BehaviorTree.Definition;

namespace AbilityKit.BehaviorTree.Authoring.Model
{
    /// <summary>
    /// 创作 JSON 的格式标识与版本常量，与运行时树定义及快照版本无关。
    /// </summary>
    public static class AuthoringSchema
    {
        /// <summary>
        /// 创作文档使用的格式标识，读取时按序号比较。
        /// </summary>
        public const string Id = "abilitykit-bt-authoring";
        /// <summary>
        /// 新文档及保存时使用的当前创作格式版本。
        /// </summary>
        public const string Version = "2.0";
        /// <summary>
        /// 读取时兼容的旧版创作格式版本；加载后文档标为当前版本。
        /// </summary>
        public const string LegacyVersion = "1.0";
    }

    /// <summary>
    /// 文档级创作元数据，不参与树执行或运行时定义导出。
    /// </summary>
    public sealed class AuthoringMetadata
    {
        /// <summary>
        /// 记录创作文档作者；新建元数据默认使用 team。
        /// </summary>
        public string Author { get; set; } = "team";
        /// <summary>
        /// 创作文档的说明文本，默认留空。
        /// </summary>
        public string Description { get; set; } = "";
    }

    /// <summary>
    /// 按节点标识保存显示信息与创作注释，不覆盖运行时节点定义。
    /// </summary>
    public sealed class AuthoringNodeMetadata
    {
        /// <summary>
        /// 此元数据对应的树内节点标识。
        /// </summary>
        public string NodeId { get; set; } = "";
        /// <summary>
        /// 创作界面使用的节点显示名称，与节点标识和注册类型独立。
        /// </summary>
        public string DisplayName { get; set; } = "";
        /// <summary>
        /// 供创作者保留的节点说明，不参与运行逻辑。
        /// </summary>
        public string Comment { get; set; } = "";
    }

    /// <summary>
    /// 记录节点在创作画布上的位置，不改变树连接或执行顺序。
    /// </summary>
    public sealed class NodeLayoutData
    {
        /// <summary>
        /// 此布局条目对应的树内节点标识。
        /// </summary>
        public string NodeId { get; set; } = "";
        /// <summary>
        /// 节点在创作画布坐标系中的横向位置。
        /// </summary>
        public float X { get; set; }
        /// <summary>
        /// 节点在创作画布坐标系中的纵向位置。
        /// </summary>
        public float Y { get; set; }
    }

    /// <summary>
    /// 保存创作画布分组的标题、矩形和成员，不建立树的父子关系。
    /// </summary>
    public sealed class AuthoringGroupData
    {
        /// <summary>
        /// 供创作文档识别分组的标识。
        /// </summary>
        public string Id { get; set; } = "";
        /// <summary>
        /// 创作画布上显示的分组标题。
        /// </summary>
        public string Title { get; set; } = "";
        /// <summary>
        /// 分组矩形在画布上的横向位置。
        /// </summary>
        public float X { get; set; }
        /// <summary>
        /// 分组矩形在画布上的纵向位置。
        /// </summary>
        public float Y { get; set; }
        /// <summary>
        /// 以画布坐标单位记录的分组宽度。
        /// </summary>
        public float Width { get; set; }
        /// <summary>
        /// 以画布坐标单位记录的分组高度。
        /// </summary>
        public float Height { get; set; }
        /// <summary>
        /// 此分组包含的节点标识列表，不表示执行顺序。
        /// </summary>
        public List<string> NodeIds { get; set; } = new();
    }

    /// <summary>
    /// 保存独立于行为树节点的画布批注及其矩形，不参与树执行。
    /// </summary>
    public sealed class AuthoringNoteData
    {
        /// <summary>
        /// 供创作文档识别批注的标识。
        /// </summary>
        public string Id { get; set; } = "";
        /// <summary>
        /// 批注在创作画布上显示的正文。
        /// </summary>
        public string Text { get; set; } = "";
        /// <summary>
        /// 批注矩形在画布上的横向位置。
        /// </summary>
        public float X { get; set; }
        /// <summary>
        /// 批注矩形在画布上的纵向位置。
        /// </summary>
        public float Y { get; set; }
        /// <summary>
        /// 批注宽度，以画布坐标单位记录，默认 240。
        /// </summary>
        public float Width { get; set; } = 240f;
        /// <summary>
        /// 批注高度，以画布坐标单位记录，默认 140。
        /// </summary>
        public float Height { get; set; } = 140f;
    }

    /// <summary>
    /// 创作文档的可变数据表示，同时保存行为树定义和创作界面所需信息。
    /// 导出运行时定义时只提取树定义，不携带布局、分组、批注或显示元数据。
    /// </summary>
    public sealed class AuthoringSourceDocument
    {
        /// <summary>
        /// 创作 JSON 的格式标识，默认使用 <see cref="AuthoringSchema.Id"/>。
        /// </summary>
        public string Schema { get; set; } = AuthoringSchema.Id;
        /// <summary>
        /// 创作 JSON 的版本，不是树定义自身的格式版本。
        /// </summary>
        public string Version { get; set; } = AuthoringSchema.Version;
        /// <summary>
        /// 文档级作者和说明信息。
        /// </summary>
        public AuthoringMetadata Metadata { get; set; } = new();
        /// <summary>
        /// 文档内的树定义，供导出流程复制和校验。
        /// </summary>
        public TreeDefinition Tree { get; set; } = new();
        /// <summary>
        /// 按节点标识关联的显示元数据列表；查询按列表顺序取首个匹配项。
        /// </summary>
        public List<AuthoringNodeMetadata> NodeMetadata { get; set; } = new();
        /// <summary>
        /// 节点的画布位置记录，不参与导出或执行。
        /// </summary>
        public List<NodeLayoutData> Layout { get; set; } = new();
        /// <summary>
        /// 创作画布的分组列表，不参与导出或执行。
        /// </summary>
        public List<AuthoringGroupData> Groups { get; set; } = new();
        /// <summary>
        /// 创作画布的批注列表，不参与导出或执行。
        /// </summary>
        public List<AuthoringNoteData> Notes { get; set; } = new();

        /// <summary>
        /// 按序号比较查找首条匹配的节点元数据；未找到时在列表末尾追加并返回新条目。
        /// 不验证节点是否存在于树定义中；新建时空引用标识保存为空字符串。
        /// </summary>
        public AuthoringNodeMetadata GetOrCreateNodeMetadata(string nodeId)
        {
            foreach (var metadata in NodeMetadata)
            {
                if (string.Equals(metadata.NodeId, nodeId, System.StringComparison.Ordinal))
                {
                    return metadata;
                }
            }

            var created = new AuthoringNodeMetadata { NodeId = nodeId ?? "" };
            NodeMetadata.Add(created);
            return created;
        }

        /// <summary>
        /// 按序号比较查找首条匹配的节点元数据，不创建条目。
        /// 未找到时返回 <see langword="false"/> 并输出空引用。
        /// </summary>
        public bool TryGetNodeMetadata(string nodeId, out AuthoringNodeMetadata metadata)
        {
            foreach (var candidate in NodeMetadata)
            {
                if (string.Equals(candidate.NodeId, nodeId, System.StringComparison.Ordinal))
                {
                    metadata = candidate;
                    return true;
                }
            }

            metadata = null!;
            return false;
        }
    }
}

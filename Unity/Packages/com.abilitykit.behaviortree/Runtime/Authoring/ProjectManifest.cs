using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Authoring
{
    /// <summary>
    /// 指定项目清单中源 JSON 应按哪种格式读取。
    /// </summary>
    public enum SourceKind
    {
        /// <summary>
        /// 源文件是运行时树定义，通过运行时 JSON 格式加载后转成创作文档供导出。
        /// </summary>
        RuntimeDefinition = 0,
        /// <summary>
        /// 源文件是创作文档，通过创作 JSON 格式加载并提取其中的树定义。
        /// </summary>
        AuthoringDocument = 1,
    }

    /// <summary>
    /// 批量导出的项目清单，声明树标识、源 JSON 目录、源格式和导出目标。
    /// 无界面导出流程和编辑器项目目录可共用此数据格式；清单本身不解析路径或验证内容。
    /// </summary>
    public sealed class ProjectManifest
    {
        /// <summary>
        /// 要读取和导出的树标识列表；在源目录中以树标识加 JSON 扩展名查找文件。
        /// </summary>
        public List<string> Trees { get; set; } = new();
        /// <summary>
        /// 源 JSON 目录；批量导出时以仓库根目录为基准解析相对路径。
        /// </summary>
        public string SourceDirectory { get; set; } = "";
        /// <summary>
        /// 所有源文件使用的读取格式，默认为运行时树定义。
        /// </summary>
        public SourceKind SourceKind { get; set; } = SourceKind.RuntimeDefinition;
        /// <summary>
        /// 运行时 JSON 的输出目录列表；相对路径以仓库根目录解析，空列表不写出文件。
        /// </summary>
        public List<string> ExportTargets { get; set; } = new();
    }

}

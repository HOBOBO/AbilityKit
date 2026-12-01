#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using AbilityKit.BattleScenario;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 为工作区卡片提供只读摘要；不写入用例，也不参与编译。
    /// </summary>
    public interface IBattleBlockCardSummary
    {
        /// <summary>
        /// 尝试把项目积木映射为可阅读的条件或输入描述。
        /// </summary>
        bool TryDescribe(BattleBlock block, out string caption);
    }

    /// <summary>
    /// 项目自定义积木的字段渲染钩子：框架窗口不知道项目积木（如 MOBA 断言积木）的字段语义，
    /// 项目实现它用下拉框/必填等友好控件渲染，替代框架的反射兜底。
    /// </summary>
    public interface IBattleBlockFieldRenderer
    {
        /// <summary>渲染一个积木的可编辑字段；返回 true 表示已处理，框架不再走反射兜底。</summary>
        bool TryDrawFields(BattleBlock block);
    }

    /// <summary>Provides project renderers with the surrounding document needed for config-aware fields.</summary>
    public sealed class BattleBlockFieldContext
    {
        public BattleBlockFieldContext(
            IReadOnlyList<BattleBlock> authoring,
            IReadOnlyList<BattleBlock> setup)
            : this(authoring, setup, null)
        {
        }

        /// <summary>
        /// 指定当前阶段；未指定时展示全部字段。
        /// </summary>
        public BattleBlockFieldContext(
            IReadOnlyList<BattleBlock> authoring,
            IReadOnlyList<BattleBlock> setup,
            BattleBlockSection? focusedSection)
            : this(authoring, setup, focusedSection, null)
        {
        }

        /// <summary>
        /// 使用工作区已经展开的环境投影，供角色与配置查询复用。
        /// </summary>
        public BattleBlockFieldContext(
            IReadOnlyList<BattleBlock> authoring,
            IReadOnlyList<BattleBlock> setup,
            BattleBlockSection? focusedSection,
            IReadOnlyList<BattleBlock>? expandedSetup)
        {
            Authoring = authoring ?? Array.Empty<BattleBlock>();
            Setup = setup ?? Array.Empty<BattleBlock>();
            FocusedSection = focusedSection;
            ExpandedSetup = expandedSetup ?? Array.Empty<BattleBlock>();
        }

        public IReadOnlyList<BattleBlock> Authoring { get; }
        public IReadOnlyList<BattleBlock> Setup { get; }
        /// <summary>
        /// 工作区中作者步骤产生的环境积木；只用于读取，不属于引用场景资产。
        /// </summary>
        public IReadOnlyList<BattleBlock> ExpandedSetup { get; }
        /// <summary>
        /// 当前工作区阶段，或全部步骤。
        /// </summary>
        public BattleBlockSection? FocusedSection { get; }
    }

    /// <summary>Optional richer renderer contract for fields that depend on other blocks in the document.</summary>
    public interface IContextualBattleBlockFieldRenderer : IBattleBlockFieldRenderer
    {
        bool TryDrawFields(BattleBlock block, BattleBlockFieldContext context);
    }

    /// <summary>项目自定义积木字段渲染器的注册表（框架窗口的 <c>DrawBlockFields</c> 反射兜底前先查这里）。</summary>
    public static class BattleBlockFieldRendererRegistry
    {
        /// <summary>当前注册的渲染器；未注册时项目积木走反射兜底。</summary>
        public static IBattleBlockFieldRenderer? Renderer { get; set; }
    }
}
#endif

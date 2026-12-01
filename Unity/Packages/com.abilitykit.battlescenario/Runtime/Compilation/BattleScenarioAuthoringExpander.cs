using System;
using System.Collections.Generic;
using System.IO;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 将作者意图和复合宏展开为按职责分区的内部积木。
    /// </summary>
    public static class BattleScenarioAuthoringExpander
    {
        /// <summary>
        /// 按输入顺序递归展开并按积木归属分区；同一区内保留追加顺序。
        /// </summary>
        public static BattleScenarioSections Expand(IEnumerable<BattleBlock> authoring)
        {
            if (authoring == null) throw new ArgumentNullException(nameof(authoring));
            var sections = new BattleScenarioSections();
            foreach (var block in authoring) ExpandBlock(block, sections, 0);
            return sections;
        }

        /// <summary>
        /// 判断积木是否可作为作者文档根项；不检查其参数或子项。
        /// </summary>
        public static bool IsAuthoringRoot(BattleBlock block) =>
            block is BattleAuthorBlock || block is BattleCompositeBlock;

        private static void ExpandBlock(BattleBlock block, BattleScenarioSections sections, int depth)
        {
            if (block == null) throw new InvalidDataException("authoring contains a null block");
            if (depth > 64) throw new InvalidDataException("authoring expansion exceeded 64 levels");
            if (block is BattleAuthorBlock authorBlock)
            {
                var expanded = authorBlock.Expand()
                    ?? throw new InvalidDataException($"{block.GetType().Name} returned a null expansion");
                foreach (var child in expanded) ExpandBlock(child, sections, depth + 1);
                return;
            }
            if (block is BattleCompositeBlock composite)
            {
                foreach (var child in composite.Children) ExpandBlock(child, sections, depth + 1);
                return;
            }
            sections.Add(block);
        }
    }
}

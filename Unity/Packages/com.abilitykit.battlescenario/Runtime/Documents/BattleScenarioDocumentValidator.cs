using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 在编译前校验资产存储形态、职责和语义分区，不执行场景。
    /// </summary>
    public static class BattleScenarioDocumentValidator
    {
        /// <summary>
        /// 收集可复用战场的结构错误；战场只保存布置积木。
        /// </summary>
        public static IReadOnlyList<string> Validate(BattleSceneDocument scene)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(scene.SceneId)) errors.Add("sceneId is required");
            ValidateStorageShape(scene.Sections, scene.Blocks, errors);

            foreach (var block in scene.GetOrderedBlocks())
                ValidateBlockTree(block, BattleBlockSection.Setup, "scene setup", errors);
            return errors.Distinct(StringComparer.Ordinal).ToArray();
        }

        /// <summary>Validates a case asset and its semantic placement.</summary>
        public static IReadOnlyList<string> Validate(BattleScenarioDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(document.CaseId)) errors.Add("caseId is required");
            ValidateStorageShape(document.Sections, document.Blocks, errors);
            if (document.Authoring.Count != 0 && (document.Sections.HasBlocks || document.Blocks.Count != 0))
                errors.Add("document cannot contain authoring together with semantic sections or legacy blocks");
            if (!BattleExecutionProfileCatalog.TryGet(document.ExecutionProfileId, out _))
                errors.Add($"unknown execution profile '{document.ExecutionProfileId}'");

            BattleScenarioSections effectiveSections;
            if (document.Authoring.Count != 0)
            {
                foreach (var block in document.Authoring)
                {
                    if (block == null || !BattleScenarioAuthoringExpander.IsAuthoringRoot(block))
                        errors.Add("authoring roots must be author blocks or composite templates");
                    else
                        ValidateAuthoringTree(block, errors);
                }
                try
                {
                    effectiveSections = BattleScenarioAuthoringExpander.Expand(document.Authoring);
                }
                catch (Exception ex)
                {
                    errors.Add("authoring expansion failed: " + ex.Message);
                    effectiveSections = new BattleScenarioSections();
                }
            }
            else
            {
                effectiveSections = document.Sections.HasBlocks
                    ? document.Sections
                    : BattleScenarioSections.FromBlocks(document.Blocks);
            }

            if (document.Authoring.Count != 0 || document.Sections.HasBlocks)
            {
                ValidateSection(effectiveSections.Settings, BattleBlockSection.Settings, "settings", errors);
                ValidateSection(effectiveSections.Setup, BattleBlockSection.Setup, "setup", errors);
                ValidateSection(effectiveSections.Timeline, BattleBlockSection.Timeline, "timeline", errors);
                ValidateSection(effectiveSections.Assertions, BattleBlockSection.Assertion, "assertions", errors);
            }
            else if (!string.IsNullOrWhiteSpace(document.ScenarioRef))
            {
                foreach (var block in document.Blocks)
                    if (ContainsSection(block, BattleBlockSection.Setup))
                        errors.Add("a case with scenarioRef cannot contain setup blocks");
            }

            if (!string.IsNullOrWhiteSpace(document.ScenarioRef) && effectiveSections.Setup.Count != 0)
                errors.Add("a case with scenarioRef cannot contain setup blocks");

            var allBlocks = effectiveSections.ToOrderedList();
            if (CountBlocks<ExecutionSettingsBlock>(allBlocks) > 1)
                errors.Add("execution settings may be declared only once per case");
            if (CountBlocks<SetScenarioSeedBlock>(allBlocks) > 1)
                errors.Add("scenario seed may be declared only once per case");
            return errors.Distinct(StringComparer.Ordinal).ToArray();
        }

        /// <summary>Throws when a reusable scene asset is invalid.</summary>
        public static void ThrowIfInvalid(BattleSceneDocument scene)
        {
            var errors = Validate(scene);
            if (errors.Count != 0) throw new InvalidDataException(string.Join("; ", errors));
        }

        /// <summary>Throws when a case asset is invalid.</summary>
        public static void ThrowIfInvalid(BattleScenarioDocument document)
        {
            var errors = Validate(document);
            if (errors.Count != 0) throw new InvalidDataException(string.Join("; ", errors));
        }

        private static void ValidateStorageShape(
            BattleScenarioSections sections,
            IReadOnlyCollection<BattleBlock> legacyBlocks,
            ICollection<string> errors)
        {
            if (sections == null) errors.Add("sections is required");
            else if (sections.HasBlocks && legacyBlocks.Count != 0)
                errors.Add("document cannot contain both semantic sections and legacy blocks");
        }

        private static void ValidateSection(
            IEnumerable<BattleBlock> blocks,
            BattleBlockSection expected,
            string name,
            ICollection<string> errors)
        {
            foreach (var block in blocks) ValidateBlockTree(block, expected, name, errors);
        }

        private static void ValidateBlockTree(
            BattleBlock block,
            BattleBlockSection expected,
            string name,
            ICollection<string> errors)
        {
            if (block == null)
            {
                errors.Add($"{name} contains a null block");
                return;
            }

            if (block is BattleCompositeBlock composite)
            {
                foreach (var child in composite.Children)
                    ValidateBlockTree(child, expected, name, errors);
                return;
            }

            if (block.Section != expected)
                errors.Add($"{block.GetType().Name} belongs to {block.Section}, not {name}");
        }

        private static bool ContainsSection(BattleBlock block, BattleBlockSection section)
        {
            if (block is BattleCompositeBlock composite)
                return composite.Children.Any(child => child != null && ContainsSection(child, section));
            return block.Section == section;
        }

        private static void ValidateAuthoringTree(BattleBlock block, ICollection<string> errors)
        {
            if (block is BattleAuthorBlock authorBlock)
            {
                foreach (var error in authorBlock.Validate())
                    errors.Add($"{block.GetType().Name}: {error}");
                return;
            }
            if (block is BattleCompositeBlock composite)
                foreach (var child in composite.Children)
                    if (child != null) ValidateAuthoringTree(child, errors);
        }

        private static int CountBlocks<T>(IEnumerable<BattleBlock> blocks) where T : BattleBlock
        {
            var count = 0;
            foreach (var block in blocks)
            {
                if (block is T) count++;
                if (block is BattleCompositeBlock composite)
                    count += CountBlocks<T>(composite.Children);
            }
            return count;
        }
    }
}

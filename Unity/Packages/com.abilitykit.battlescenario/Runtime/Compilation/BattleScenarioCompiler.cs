using System;
using System.Collections.Generic;
using System.IO;
using AbilityKit.Scenario;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 按序把测试积木转换成玩法中立的 <see cref="TestScenario"/>，不执行场景。
    /// </summary>
    public static class BattleScenarioCompiler
    {
        /// <summary>
        /// 编译已展开的积木；复合积木按子项顺序递归展平，不按时间戳重排。
        /// </summary>
        public static TestScenario Compile(string caseId, IReadOnlyList<BattleBlock> blocks)
        {
            var builder = new BattleScenarioBuilder { CaseId = caseId };
            foreach (var block in blocks) CompileBlock(block, builder);
            return builder.Build();
        }

        /// <summary>
        /// 校验并编译用例文档，依次应用执行配置、引用场景的布置和用例自身积木。
        /// </summary>
        /// <remarks>
        /// 引用场景时必须提供解析器。文档校验不取代对编译结果的场景结构或业务校验。
        /// </remarks>
        public static TestScenario Compile(
            BattleScenarioDocument document,
            Func<string, BattleSceneDocument>? sceneResolver = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            BattleScenarioDocumentValidator.ThrowIfInvalid(document);

            var blocks = new List<BattleBlock>();
            blocks.Add(BattleExecutionProfileCatalog.Resolve(document.ExecutionProfileId).CreateBlock());
            if (!string.IsNullOrWhiteSpace(document.ScenarioRef))
            {
                if (sceneResolver == null)
                    throw new InvalidOperationException(
                        $"Case '{document.CaseId}' references scene '{document.ScenarioRef}', but no scene resolver was provided.");
                var scene = sceneResolver(document.ScenarioRef)
                    ?? throw new InvalidDataException($"Scene resolver returned null for '{document.ScenarioRef}'.");
                BattleScenarioDocumentValidator.ThrowIfInvalid(scene);
                blocks.AddRange(scene.GetOrderedBlocks());
            }

            blocks.AddRange(document.GetOrderedBlocks());
            return Compile(document.CaseId, blocks);
        }

        /// <summary>
        /// 从用例文件编译；相对场景引用以用例文件所在目录为基准。
        /// </summary>
        public static TestScenario CompileFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Case path is required.", nameof(path));
            var document = BattleScenarioCodec.Load(path);
            return Compile(document, reference =>
                BattleScenarioCodec.LoadScene(BattleScenarioCodec.ResolveScenePath(path, reference)));
        }

        private static void CompileBlock(BattleBlock? block, BattleScenarioBuilder builder)
        {
            switch (block)
            {
                case null:
                    break;
                case BattleAtomicBlock atomic:
                    atomic.Compile(builder);
                    break;
                case BattleCompositeBlock composite:
                    foreach (var child in composite.Children) CompileBlock(child, builder);
                    break;
            }
        }
    }
}

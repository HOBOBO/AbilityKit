using System.Collections.Generic;
using System;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 供宿主配置解析器和运行器的程序集级入口；不创建或执行运行器。
    /// </summary>
    public static class BattleScenarioRunnerRegistry
    {
        /// <summary>
        /// 获取或设置仅解析为积木列表的兼容入口。
        /// </summary>
        public static Func<string, IReadOnlyList<BattleBlock>> DslParser { get; set; }
            = BattleScenarioDslParser.Parse;
        /// <summary>
        /// 获取或设置解析文档的入口，保留场景引用、标签及语义分区。
        /// </summary>
        public static Func<string, string, BattleScenarioDocument> DocumentDslParser { get; set; }
            = BattleScenarioDslParser.ParseDocument;
        /// <summary>
        /// 获取或设置当前的单场景运行器；未注册时为 null。
        /// </summary>
        public static IBattleScenarioRunner? Runner { get; set; }

        /// <summary>
        /// 获取或设置当前的批量运行器；未注册时为 null。
        /// </summary>
        public static IBattleScenarioBatchRunner? BatchRunner { get; set; }
    }
}

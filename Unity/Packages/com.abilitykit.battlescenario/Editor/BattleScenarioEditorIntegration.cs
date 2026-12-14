#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbilityKit.Scenario;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 项目为用例编辑器提供仓库目录、项目搜索词和画面播放入口；不改变场景编译或断言运行契约。
    /// </summary>
    public static class BattleScenarioEditorIntegration
    {
        internal readonly struct HeroChoice
        {
            internal readonly int Id, Attributes;
            internal readonly string Name;
            internal readonly bool UsesBoundTemplate;
            internal HeroChoice(int id, int attributes, string name, bool usesBoundTemplate = false) =>
                (Id, Attributes, Name, UsesBoundTemplate) = (id, attributes, name, usesBoundTemplate);
        }

        internal static Func<IReadOnlyList<HeroChoice>>? SpatialHeroCatalog { get; set; }
        internal static Func<IReadOnlyList<AttributeChoice>>? SpatialAttributeCatalog { get; set; }
        internal static Func<int, IReadOnlyDictionary<int, int>?>? SpatialHeroSkillSlots { get; set; }

        internal readonly struct AttributeChoice
        {
            internal readonly int Id;
            internal readonly string Name;
            internal AttributeChoice(int id, string name) => (Id, Name) = (id, name);
        }

        /// <summary>
        /// 需要递归索引的项目用例目录，允许位于 Unity Assets 之外。
        /// </summary>
        public static IReadOnlyList<string> CaseDirectories { get; set; } = Array.Empty<string>();

        /// <summary>
        /// 从已读取的用例提取项目级搜索词，例如英雄显示名与技能槽位。
        /// </summary>
        public static Func<BattleScenarioDocument, IEnumerable<string>>? SearchTerms { get; set; }

        internal static Func<BattleBlock, string?>? AssertionReportGroup { get; set; }

        internal static Func<TestScenario, IReadOnlyList<string>>? ValidateProjectScenario { get; set; }

        internal static IReadOnlyList<BattleScenarioAcceptanceTemplate> AcceptanceTemplates { get; set; } =
            Array.Empty<BattleScenarioAcceptanceTemplate>();

        /// <summary>
        /// 播放已保存用例；第二个参数为 true 表示无交互预览。返回 false 表示未启动。
        /// </summary>
        public static Func<string, bool, bool>? PlaySavedCase { get; set; }

        /// <summary>
        /// 将已保存用例交给项目提供的独立预览窗口。
        /// </summary>
        internal static Action<string>? OpenSkillPreview { get; set; }

        /// <summary>
        /// 根据用例标签返回可选的第二种预览入口；未匹配时不显示按钮。
        /// </summary>
        internal static Func<IReadOnlyList<string>, (string Label, Action<string> Open)?>? AlternateSkillPreview { get; set; }

        /// <summary>
        /// 以项目内模型标识创建只读演员投影视图；缺少资源时返回空。
        /// </summary>
        public static Func<int, IActorReplayPreview?>? CreateActorReplayPreview { get; set; }

        /// <summary>
        /// 运行指定的离线施法和解或降级配方。
        /// </summary>
        internal static Func<LocalStateSyncReplay.SkillReplayCase, LocalStateSyncReplay>? CaptureStateSyncSkillReplay { get; set; }

        /// <summary>
        /// 在编辑器主线程分段录制；空值仅让出更新，首份完整录制结束任务。枚举器释放时应清理未完成的录制。
        /// </summary>
        internal static Func<LocalStateSyncReplay.SkillReplayCase, IEnumerable<LocalStateSyncReplay?>>? PrepareStateSyncSkillReplay { get; set; }

        /// <summary>
        /// 运行离线弹体表现样例并返回逐 Tick 观察；布尔值指定权威确认或拒绝。
        /// </summary>
        internal static Func<bool, Task<LocalStateSyncReplay>>? CaptureProjectilePresentationReplay { get; set; }
    }

    /// <summary>
    /// 项目提供的验收模板；界面只显示业务描述，展开时使用配套场景与现有 DSL。
    /// </summary>
    internal sealed class BattleScenarioAcceptanceTemplate
    {
        internal BattleScenarioAcceptanceTemplate(string title, string scene, string input, string expectedResult,
            Func<string> resolveScenePath, string dsl)
        {
            Title = title;
            Scene = scene;
            Input = input;
            ExpectedResult = expectedResult;
            ResolveScenePath = resolveScenePath;
            Dsl = dsl;
        }

        internal string Title { get; }
        internal string Scene { get; }
        internal string Input { get; }
        internal string ExpectedResult { get; }
        internal Func<string> ResolveScenePath { get; }
        internal string Dsl { get; }
    }

    /// <summary>
    /// 只消费已录制姿态的项目预览。视图不执行世界、输入或玩法事件。
    /// </summary>
    public interface IActorReplayPreview : IDisposable
    {
        /// <summary>
        /// 同镜头绘制权威与预测模型。空姿态隐藏对应模型，镜头范围在整份录制内固定。
        /// </summary>
        void Draw(Rect rect, Bounds recordedBounds, Pose? authority, Pose? prediction);
    }

    /// <summary>
    /// 可选的同镜头弹体标记，仅消费已录制位置。
    /// </summary>
    public interface IFlightReplayPreview : IActorReplayPreview
    {
        void SetFlightPositions(Vector3? authority, Vector3? prediction);
    }

    /// <summary>
    /// 可选的正式飞行特效预览，不生成逻辑实体，也不处理命中与退场事件。
    /// </summary>
    public interface IFlightEffectReplayPreview : IFlightReplayPreview
    {
        /// <summary>
        /// 按录制姿态和年龄取样预测特效。成功时可隐藏预测标记；空姿态撤销特效。
        /// </summary>
        bool SetPredictedFlightEffect(int projectileTemplateId, Pose? pose, float ageSeconds);
    }

    /// <summary>
    /// 可选的双轨特效预览；权威轨只读取已提交样本，使用独立的弱化外观。
    /// </summary>
    public interface IDualFlightEffectReplayPreview : IFlightEffectReplayPreview
    {
        /// <summary>
        /// 按权威样本独立取样。没有样本或资源不可用时隐藏特效，由窗口决定是否显示标记。
        /// </summary>
        bool SetAuthorityFlightEffect(int projectileTemplateId, Pose? pose, float ageSeconds);
    }

    /// <summary>
    /// 对当前帧的可撤销施法动作取样；无进度时恢复中立姿态，不补播历史动作。
    /// </summary>
    public interface ICastReplayPreview : IActorReplayPreview
    {
        /// <summary>
        /// 以配方技能和逻辑世界的已录制进度采样表现；不执行战斗逻辑。
        /// </summary>
        void SetPredictedCast(int skillId, int? elapsedMs);
    }

    public interface ICastActionReplayPreview : ICastReplayPreview
    {
        void SetPredictedCast(int skillId, int? elapsedMs, string castingPath);
    }
}
#endif

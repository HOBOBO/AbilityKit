#if UNITY_EDITOR
using System;
using System.Linq;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Scenario;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 只绑定用例重点的显示投影，不把战斗积木交给 Odin 序列化或编辑。
    /// </summary>
    internal sealed class MobaBattleScenarioFocusInspector : IBattleScenarioFocusInspector
    {
        private readonly FocusDetails _details = new FocusDetails();
        private PropertyTree _tree;

        public void Draw(BattleScenarioFocusRow row)
        {
            _details.Summary = row.Caption;
            _details.Source = row.SourceTitle;
            _details.Origin = row.FromScene ? "引用场景 · 修改后需保存场景" :
                ReferenceEquals(row.Source, row.Output) ? "用例步骤" : "组合步骤的展开项";
            _details.Detail = Explain(row);
            _details.Type = row.Output.GetType().Name;
            _tree ??= PropertyTree.Create(_details);
            _tree.Draw(false);
        }

        internal static string Explain(BattleScenarioFocusRow row) => row.Output switch
        {
            SpawnActorBlock actor => $"阵营：{actor.TeamId}\n属性模板：{Template(actor.AttributeTemplateId)}\n" +
                $"出生位置：{Vector(actor.Position)}\n绑定玩家：{Display(actor.PlayerId, "未绑定")}",
            PlaceObstacleBlock obstacle => $"形状：{obstacle.Shape}\n位置：{Vector(obstacle.Position)}\n尺寸：{Vector(obstacle.Size)}\n碰撞配置：{obstacle.CollisionProfileId}",
            ExecutionSettingsBlock settings => $"结束方式：{settings.EndCondition}\n固定时长：{settings.DurationMs} ms",
            TimelineStepBlock input => $"{Time(row)}\n执行者：{Display(input.ActorAlias)}\n目标：{Display(input.TargetAlias)}\n" +
                $"技能槽位：{input.Slot}\n落点：{Vector(input.Position)}\n方向：{Vector(input.Direction)}",
            MoveToBlock move => $"{Time(row)}\n执行者：{Display(move.ActorAlias)}\n目的地：{Vector(move.Position)}",
            WaitBlock wait => $"{Time(row)}\n等待 {wait.DurationMs} ms",
            CommandBlock command => $"{Time(row)}\n执行者：{Display(command.ActorAlias)}\n目标：{Display(command.TargetAlias)}\n" +
                (command.Parameters.Count == 0 ? "没有额外参数" : string.Join("\n", command.Parameters.Select(parameter => $"{parameter.Key}：{parameter.Value}"))),
            AssertTraceBlock trace => $"事件：{MobaAssertionFieldRenderer.EventCaption(trace.Kind, trace.ConfigId)}\n" +
                $"通过条件：至少 {trace.MinCount} 次" + (trace.MaxCount > 0 ? $"，至多 {trace.MaxCount} 次" : "，不设上限") + Effect(trace.UnderEffectId),
            AssertNoTraceBlock trace => $"通过条件：未出现 {MobaAssertionFieldRenderer.EventCaption(trace.Kind, trace.ConfigId)}" + Effect(trace.UnderEffectId),
            AssertStateBlock state => $"对象：{Display(state.Alias)}\n检查属性：{state.Property}\n预期值：{Display(state.ExpectedValue)}",
            AssertContextBlock context => $"对象：{Display(context.Alias)}\n检查属性：{context.Property}\n预期值：{Display(context.ExpectedValue)}",
            _ => string.Empty
        };

        private static string Time(BattleScenarioFocusRow row) => $"触发时间：{row.Time} ms · 同刻第 {row.OrderAtTime} 条";
        private static string Display(string text, string fallback = "未指定") => string.IsNullOrWhiteSpace(text) ? fallback : text;
        private static string Vector(TestVector3? vector) => vector is TestVector3 value
            ? $"({value.X:0.##}, {value.Y:0.##}, {value.Z:0.##})" : "未指定";
        private static string Template(int id) => id > 0 ? MobaBattleScenarioConfigCatalog.FindAttributeTemplate(id)?.Name ?? $"#{id}" : "未指定";
        private static string Effect(int id) => id > 0 ? $"\n父效果：{MobaBattleScenarioConfigCatalog.FindEffect(id)?.Name ?? $"#{id}"}" : string.Empty;

        public void Dispose()
        {
            _tree?.Dispose();
            _tree = null;
        }

        private sealed class FocusDetails
        {
            [ShowInInspector, BoxGroup("重点"), HideLabel, DisplayAsString(false)]
            internal string Summary;

            [ShowInInspector, BoxGroup("参数与条件"), ShowIf(nameof(HasDetail)), HideLabel, DisplayAsString(false)]
            internal string Detail;

            [ShowInInspector, FoldoutGroup("原始步骤与诊断", false), LabelText("声明步骤"), DisplayAsString]
            internal string Source;

            [ShowInInspector, FoldoutGroup("原始步骤与诊断", false), LabelText("归属"), DisplayAsString]
            internal string Origin;

            [ShowInInspector, FoldoutGroup("原始步骤与诊断", false), LabelText("积木类型"), DisplayAsString]
            internal string Type;

            private bool HasDetail => !string.IsNullOrEmpty(Detail);
        }
    }
}
#endif

using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从当前技能预览显示少量可定位的诊断事实。不执行场景，也不从配置引用推断因果。
    /// </summary>
    internal sealed class MobaExplainPreviewSection : IExplainDetailsSectionProvider
    {
        private const int RowLimit = 8;
        private static readonly ConditionalWeakTable<ExplainNode, SkillScope> Scopes = new();

        private sealed class SkillScope
        {
            internal readonly int Id;
            internal readonly bool Passive;
            internal readonly IReadOnlyList<BattleScenarioCaseEntry> Cases;
            internal readonly HashSet<(BattleDiagnosticDefinitionKind Kind, int Id)> Objects;

            internal SkillScope(int id, bool passive, IReadOnlyList<BattleScenarioCaseEntry> cases,
                IEnumerable<(BattleDiagnosticDefinitionKind Kind, int Id)> objects)
            {
                Id = id;
                Passive = passive;
                Cases = cases;
                Objects = new HashSet<(BattleDiagnosticDefinitionKind Kind, int Id)>(objects);
            }
        }

        public int Priority => 110;

        internal static void Attach(ExplainNode node, int skillId, bool passive,
            IReadOnlyList<BattleScenarioCaseEntry> cases, IEnumerable<(BattleDiagnosticDefinitionKind Kind, int Id)> objects) =>
            Scopes.Add(node, new SkillScope(skillId, passive, cases, objects));

        public bool CanProvide(ExplainNode node, ExplainDetailsContext context) => node != null && Scopes.TryGetValue(node, out _);

        public void Build(VisualElement container, ExplainNode node, ExplainDetailsContext context)
        {
            if (!Scopes.TryGetValue(node, out var scope)) return;
            var section = new Foldout { name = "moba-preview-observation", text = "战斗用例与本次观测", value = false };
            section.style.marginTop = 10;
            var cases = new Foldout { text = $"{(scope.Passive ? "被动" : "主动")}用例 · {scope.Cases.Count}", value = scope.Cases.Count <= 4 };
            foreach (var entry in scope.Cases)
                cases.Add(new Button(() => MobaSkillPreviewWindow.OpenSkill(scope.Id, scope.Passive, node.Title, casePath: entry.Path))
                    { text = entry.Label, name = "moba-case-" + entry.CaseId, tooltip = entry.CaseId, style = { whiteSpace = WhiteSpace.Normal } });
            section.Add(cases);
            var body = new VisualElement();
            section.Add(body);
            section.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                MobaSkillPreviewWindow.ObservationChanged += Render;
                Render();
            });
            section.RegisterCallback<DetachFromPanelEvent>(_ => MobaSkillPreviewWindow.ObservationChanged -= Render);
            Render();
            container.Add(section);

            void Render()
            {
                body.Clear();
                if (!scope.Passive)
                    body.Add(new Button(() => MobaSkillFlowWorkbench.OpenComparison(scope.Id)) { text = "查看该技能的 Flow 变更与校验" });
                var current = MobaSkillPreviewWindow.CurrentObservation;
                if (current == null || current.SkillId != scope.Id || current.Passive != scope.Passive)
                {
                    body.Add(Text("当前技能没有可用的预览观测。请打开战斗预览，等待用例生成；配置变更后可在预览中点「刷新并重跑」。"));
                    return;
                }

                var capture = current.Capture;
                var maxFrame = capture.Timeline.Frames.Count - 1;
                body.Add(Text($"{current.Case.Label} · {current.Case.CaseId} · 0–{maxFrame} 帧 / {capture.Timeline.TickRate} Hz"));
                body.Add(Text($"独立用例校验：{current.Acceptance.Status}（不等同于实演观测）"));
                if (capture.FlowRevision != null)
                    body.Add(Text($"本次读取的已发布 Flow：{MobaSkillFlowRevision.Short(capture.FlowRevision)}（仅此技能的预施法及施法 Flow）"));
                if (capture.Observations == null)
                {
                    body.Add(Text("本次预览未采集诊断事件。"));
                    return;
                }

                var metrics = capture.Observations.Metrics;
                if (metrics.EvictedCount != 0 || metrics.RejectedCount != 0)
                    body.Add(Text("诊断事件有截断或丢失，以下仅代表保留样本。"));
                if (capture.InputRejections.Count > 0)
                    body.Add(Text($"有 {capture.InputRejections.Count} 条输入未成功执行；详情见战斗预览。"));
                var objects = new HashSet<(BattleDiagnosticDefinitionKind, int)>(scope.Objects);
                objects.UnionWith(capture.CaseObjects);
                var rows = SelectRows(capture.Observations.Events, scope.Id, scope.Passive, objects, maxFrame)
                    .GroupBy(row => (Label: EventLabel(row.Event), row.Event.DefinitionKind, row.Event.ConfigId, row.Attributed))
                    .OrderByDescending(group => group.Key.Attributed)
                    .ThenBy(group => group.First().Event.Frame).ThenBy(group => group.First().Event.Sequence).ToArray();
                if (rows.Length == 0)
                {
                    body.Add(Text("本次样本未观察到技能配置或用例关注对象的事件；不代表其他分支不会触发。"));
                    return;
                }

                body.Add(Text("同一施法来源不等于相邻对象互为因果；没有来源证据的记录仅作为同用例观察。"));
                foreach (var group in rows.Take(RowLimit))
                {
                    var (observation, attributed) = group.First();
                    var identity = observation.SubjectObject.HasRuntimeId ? $" · 实例 #{observation.SubjectObject.RuntimeId}" : "";
                    var target = observation.TargetActorId > 0 ? $" · 目标 #{observation.TargetActorId}" : "";
                    var repeats = group.Count() > 1 ? $" · 共 {group.Count()} 条，定位首条" : "";
                    var origin = attributed ? $"同一施法来源 #{observation.RootContextId}" : "无法归因";
                    var caseOnly = scope.Objects.Contains((observation.DefinitionKind, observation.ConfigId)) ? "" : " · 用例关注对象";
                    var row = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
                    row.Add(new Button(() => current.OpenFrame(observation.Frame)) { text = $"第 {observation.Frame} 帧" });
                    row.Add(Text($"{group.Key.Label} #{observation.ConfigId}{identity}{target}{caseOnly} · {origin}{repeats}"));
                    body.Add(row);
                }
                if (rows.Length > RowLimit) body.Add(Text($"仅展示 {RowLimit} 组代表观测，共 {rows.Length} 组。"));
            }
        }

        internal static string EventLabel(BattleDiagnosticEvent observation)
        {
            if (observation.Payload.TryGetBuffLifecycle(out var lifecycle))
            {
                return lifecycle.Stage switch
                {
                    BattleDiagnosticBuffLifecycleStage.Refreshed => "刷新 Buff",
                    BattleDiagnosticBuffLifecycleStage.StackChanged => "Buff 层数变化",
                    BattleDiagnosticBuffLifecycleStage.Interval => "Buff 周期触发",
                    BattleDiagnosticBuffLifecycleStage.Removed when lifecycle.RemoveReason == (int)MobaExecutionEndReason.Expired
                        => "Buff 到期移除",
                    _ => Describe(observation.Kind)
                };
            }
            return Describe(observation.Kind);
        }

        /// <summary>
        /// 只用同一世界、来源角色和显式施法根归因。类型化模板匹配仅用于筛选，不作为归因依据。
        /// </summary>
        internal static IEnumerable<(BattleDiagnosticEvent Event, bool Attributed)> SelectRows(
            IReadOnlyList<BattleDiagnosticEvent> events, int skillId, bool passive,
            ISet<(BattleDiagnosticDefinitionKind Kind, int Id)> objects, int maxFrame)
        {
            var starts = events.Where(item => item.Kind == BattleDiagnosticEventKind.SkillRuntimeStarted &&
                    item.Frame >= 0 && item.Frame <= maxFrame && item.RootContextId > 0 && item.SourceActorId > 0 &&
                    item.Outcome is BattleDiagnosticEventOutcome.None or BattleDiagnosticEventOutcome.Succeeded)
                .ToLookup(item => (item.Scope, item.RootContextId, item.SourceActorId));
            foreach (var item in events)
            {
                if (item.Frame < 0 || item.Frame > maxFrame || item.Outcome != BattleDiagnosticEventOutcome.Succeeded ||
                    Describe(item.Kind) == null || !objects.Contains((item.DefinitionKind, item.ConfigId))) continue;
                var source = starts[(item.Scope, item.RootContextId, item.SourceActorId)];
                var attributed = !passive && source.Any(anchor => anchor.ConfigId == skillId &&
                    anchor.Frame <= item.Frame && anchor.Sequence < item.Sequence &&
                    (item.SourceActor.Generation == 0 || anchor.SourceActor.Generation == 0 ||
                    item.SourceActor.Generation == anchor.SourceActor.Generation)) && source.All(anchor => anchor.ConfigId == skillId);
                yield return (item, attributed);
            }
        }

        private static string Describe(BattleDiagnosticEventKind kind) => kind switch
        {
            BattleDiagnosticEventKind.BuffAdded => "施加 Buff",
            BattleDiagnosticEventKind.BuffRemoved => "移除 Buff",
            BattleDiagnosticEventKind.AreaSpawned => "创建区域",
            BattleDiagnosticEventKind.AreaEnded => "结束区域",
            BattleDiagnosticEventKind.ProjectileSpawned => "生成投射物",
            BattleDiagnosticEventKind.ProjectileHit => "投射物命中",
            BattleDiagnosticEventKind.ProjectileEnded => "结束投射物",
            _ => null
        };

        private static Label Text(string value) => new(value) { style = { whiteSpace = WhiteSpace.Normal } };
    }
}

using System;
using System.IO;
using System.Linq;
using AbilityKit.Battle.SearchTarget;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Share.Config;
using UnityEditor;
using UnityEngine;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaTargetQueryWorkbook;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 编辑现有查询的形状参数，并在可调瞄准的固定样例上展示查询结果。
    /// </summary>
    internal sealed class MobaTargetQueryPanel
    {
        private static readonly MobaTargetQueryPreview.Sample[] Samples =
        {
            new MobaTargetQueryPreview.Sample(1, "施法者", Vector2.zero, Team.Team1, UnitSubType.Hero),
            new MobaTargetQueryPreview.Sample(2, "近处敌方英雄", new Vector2(0.7f, 1.5f), Team.Team2, UnitSubType.Hero),
            new MobaTargetQueryPreview.Sample(3, "远处敌方英雄", new Vector2(1.7f, 6f), Team.Team2, UnitSubType.Hero),
            new MobaTargetQueryPreview.Sample(4, "敌方小兵", new Vector2(-1.3f, 2.7f), Team.Team2, UnitSubType.Minion),
            new MobaTargetQueryPreview.Sample(5, "友方英雄", new Vector2(-2.2f, 1.4f), Team.Team1, UnitSubType.Hero),
            new MobaTargetQueryPreview.Sample(6, "无战斗生命对象", new Vector2(2.4f, 3.2f), Team.Team2, UnitSubType.None, false)
        };
        private static readonly string[] ExplicitOptions = new[] { "未指定" }.Concat(Samples.Skip(1).Select(sample => sample.Label)).ToArray();
        private static readonly string[] PointOptions = { "默认（施法者）", "施法者", "瞄准点 / 方向", "显式目标", "投射物命中点 / 方向" };
        private static readonly Color ShapeColor = new Color(0.32f, 0.75f, 1f, 0.95f);
        private static readonly Color SourceColor = new Color(1f, 0.72f, 0.37f, 0.95f);
        private static readonly Color SelectedColor = new Color(0.28f, 0.87f, 0.53f);
        private static readonly Color EligibleColor = new Color(1f, 0.74f, 0.28f);
        private static readonly Color RejectedColor = new Color(0.98f, 0.41f, 0.40f);
        private static readonly Color OutsideColor = new Color(0.55f, 0.58f, 0.64f);
        private (SearchQueryTemplateMO Template, MobaTargetQueryPreview.Result Result, string Error) _source;
        private (SearchQueryTemplateMO Template, MobaTargetQueryPreview.Result Result, string Error) _draft;
        private bool _initialized;
        private int _sampleId = 2;
        private float _heading;
        private float _distance = 3f;
        private int _explicitOption;

        internal void Draw(MobaMappedWorkbook.Row row, string[] scalars, Draft draft, bool changed)
        {
            using var update = new EditorGUI.ChangeCheckScope();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("目标查询 · 同场景对照", EditorStyles.boldLabel);
            _heading = EditorGUILayout.Slider("瞄准朝向（度）", _heading, -180f, 180f);
            _distance = EditorGUILayout.Slider("瞄准距离（单位）", _distance, 0f, 30f);
            _explicitOption = EditorGUILayout.Popup("显式目标样例", _explicitOption, ExplicitOptions);
            var direction = new Vector2(Mathf.Sin(_heading * Mathf.Deg2Rad), Mathf.Cos(_heading * Mathf.Deg2Rad));
            var aim = direction * _distance;
            var explicitId = _explicitOption == 0 ? 0 : Samples[_explicitOption].Id;
            var sampleChanged = update.changed;
            if (sampleChanged || !_initialized) _source = Preview(row, row.Values, null, aim, direction, explicitId);
            if (changed || sampleChanged || !_initialized)
                _draft = scalars.SequenceEqual(row.Values) && !draft.IsDirty ? _source : Preview(row, scalars, draft, aim, direction, explicitId);
            _initialized = true;
            if (_source.Error != null) EditorGUILayout.HelpBox($"源表：{_source.Error}", MessageType.Warning);
            if (_draft.Error != null) EditorGUILayout.HelpBox($"草稿：{_draft.Error}", _draft.Template == null ? MessageType.Error : MessageType.Warning);
            if (_source.Result != null || _draft.Result != null)
            {
                DrawComparison(aim, direction);
                DrawResults();
            }
            EditorGUILayout.HelpBox("两侧共用样例、瞄准和比例尺，不读取实战。未模拟存活、免选、调用方数量覆盖等额外限制；投射物命中点以瞄准点代入。", MessageType.Info);
        }

        internal static void DrawRules(MobaTargetQueryWorkbook query, Draft draft)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("查询来源与规则", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("显式目标策略", query.PolicyLabel);
            EditorGUILayout.LabelField("候选来源", query.ProviderLabel);
            if (draft.RuleCount == 0) EditorGUILayout.LabelField("无附加查询规则", EditorStyles.miniLabel);
            for (var index = 0; index < draft.RuleCount; index++)
            {
                SearchTargetRuleKind kind;
                try { kind = draft.RuleKind(index); }
                catch (Exception error) { EditorGUILayout.HelpBox(error.Message, MessageType.Warning); continue; }
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"{index + 1:D2}　{RuleLabel(kind)}", EditorStyles.boldLabel);
                    foreach (var field in EditableFields(kind))
                    {
                        var value = draft.Get(index, field);
                        if (field == ShapeField.Center || field == ShapeField.Forward)
                        {
                            if (string.IsNullOrWhiteSpace(value) || Enum.TryParse<SearchTargetPointKind>(value, false, out var point) &&
                                Enum.IsDefined(typeof(SearchTargetPointKind), point) && (int)point >= 0 && (int)point + 1 < PointOptions.Length)
                            {
                                var option = string.IsNullOrWhiteSpace(value) ? 0 : (int)ReadEnum<SearchTargetPointKind>(value) + 1;
                                var next = EditorGUILayout.Popup(FieldLabel(field), option, PointOptions);
                                if (next != option) draft.Set(index, field, next == 0 ? string.Empty : ((SearchTargetPointKind)(next - 1)).ToString());
                            }
                            else draft.Set(index, field, EditorGUILayout.TextField(FieldLabel(field), value));
                        }
                        else draft.Set(index, field, EditorGUILayout.TextField(FieldLabel(field), value));
                        try { ValidateShapeField(field, draft.Get(index, field)); }
                        catch (InvalidDataException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
                    }
                    if (kind == SearchTargetRuleKind.RequireUnitSubType)
                        EditorGUILayout.LabelField("单位子类型（只读）", draft.Values[index][5]);
                }
            }
            EditorGUILayout.LabelField("排序与选取（只读）", EditorStyles.boldLabel);
            foreach (var scorer in query.ScorerLabels) EditorGUILayout.LabelField(scorer);
            EditorGUILayout.LabelField("选取方式", query.SelectorLabel);
        }

        internal bool IsValid => _draft.Template != null;

        internal static void DrawLimitIssue(string value)
        {
            try { ReadLimit(value); }
            catch (InvalidDataException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
        }

        internal static (SearchQueryTemplateMO Template, MobaTargetQueryPreview.Result Result, string Error) Preview(
            MobaMappedWorkbook.Row row, string[] scalars, Draft draft, Vector2 aim, Vector2 direction, int explicitId)
        {
            SearchQueryTemplateMO template = null;
            try
            {
                template = row.Query.Build(row.Key, scalars[0], scalars[1], draft);
                return (template, MobaTargetQueryPreview.Run(template, Samples, aim, direction, explicitId), null);
            }
            catch (Exception error)
            {
                return (template, null, (template == null ? "配置无效：" : "样例无法运行：") + error.Message);
            }
        }

        private static string RuleLabel(SearchTargetRuleKind kind) => kind switch
        {
            SearchTargetRuleKind.CircleShape => "圆形范围",
            SearchTargetRuleKind.SectorShape => "扇形范围",
            SearchTargetRuleKind.RectangleShape => "矩形范围",
            SearchTargetRuleKind.CapsuleShape => "胶囊范围",
            SearchTargetRuleKind.ExcludeCaster => "排除施法者",
            SearchTargetRuleKind.ExcludeExplicitTarget => "排除显式目标",
            SearchTargetRuleKind.RequireCasterTeam => "只接受同队单位",
            SearchTargetRuleKind.RequireCombatHealth => "要求战斗生命组件",
            SearchTargetRuleKind.RequireUnitSubType => "要求指定单位子类型",
            _ => kind.ToString()
        };

        private static (Color Color, string Text) Status(MobaTargetQueryPreview.Result result, SearchQueryTemplateMO template, int id)
        {
            if (result == null) return (OutsideColor, "无样例结果");
            var outcome = result.Outcome(id);
            if (outcome.Rank > 0) return (SelectedColor, $"选中 · 第 {outcome.Rank} 位");
            if (!outcome.Decision.HasValue) return (OutsideColor, "未进入候选来源");
            if (outcome.Decision == SearchCandidateDecision.Eligible) return (EligibleColor, "符合规则 · 未入选");
            var ruleIndex = outcome.RuleIndex - 1;
            if (outcome.Decision == SearchCandidateDecision.RuleRejected && ruleIndex >= 0 && ruleIndex < template.Rules.Length)
                return (RejectedColor, $"规则 {ruleIndex + 1} 未通过 · {RuleLabel((SearchTargetRuleKind)template.Rules[ruleIndex].Kind)}");
            return (RejectedColor, $"未通过 · {outcome.Decision}");
        }

        private void DrawResults()
        {
            EditorGUILayout.LabelField($"选中顺序：{Selection(_source.Result)} → {Selection(_draft.Result)}", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("选择样例单位，查看它在两边分别如何被筛选。", EditorStyles.wordWrappedMiniLabel);
            foreach (var sample in Samples)
            {
                var changed = _source.Result != null && _draft.Result != null && _source.Result.Outcome(sample.Id) != _draft.Result.Outcome(sample.Id);
                if (GUILayout.Button($"#{sample.Id} {sample.Label}{(changed ? "　· 结果变化" : string.Empty)}",
                    _sampleId == sample.Id ? EditorStyles.miniButtonMid : EditorStyles.miniButton))
                {
                    _sampleId = sample.Id;
                }
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"#{_sampleId} · 判定路径", EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"源表：{Status(_source.Result, _source.Template, _sampleId).Text}", EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField($"草稿：{Status(_draft.Result, _draft.Template, _sampleId).Text}", EditorStyles.wordWrappedLabel);
            }
        }

        private static string Selection(MobaTargetQueryPreview.Result result) => result == null ? "无法预览"
            : result.Selected.Length == 0 ? "未选中" : string.Join("、", result.Selected.Select(id => $"#{id}"));

        private void DrawComparison(Vector2 aim, Vector2 direction)
        {
            var extent = Mathf.Max(7f, aim.magnitude + 1f);
            foreach (var result in new[] { _source.Result, _draft.Result })
            {
                if (result == null) continue;
                foreach (var shape in result.Shapes)
                {
                    var offset = Mathf.Max(Mathf.Abs(shape.Center.x), Mathf.Abs(shape.Center.y));
                    extent = Mathf.Max(extent, offset + Mathf.Max(shape.Rule.Radius, shape.Rule.Width * 0.5f) + shape.Rule.Length * 0.5f + 1f);
                }
            }
            var comparison = GUILayoutUtility.GetRect(150f, 210f, GUILayout.ExpandWidth(true));
            var width = (comparison.width - 6f) * 0.5f;
            DrawSide(comparison.x, "源表", SourceColor, _source.Result, _source.Template);
            DrawSide(comparison.x + width + 6f, "草稿", ShapeColor, _draft.Result, _draft.Template);
            EditorGUILayout.LabelField("白线：瞄准方向　·　白框：当前检查的样例", EditorStyles.wordWrappedMiniLabel);

            void DrawSide(float left, string title, Color color, MobaTargetQueryPreview.Result result, SearchQueryTemplateMO template)
            {
                if (Event.current.type != EventType.Repaint) return;
                EditorGUI.LabelField(new Rect(left, comparison.y, width, 18f), title, EditorStyles.boldLabel);
                var bounds = new Rect(left, comparison.y + 20f, width, comparison.height - 20f);
                DrawDiagram(bounds, result, template, aim, direction, extent, color);
            }
        }

        private void DrawDiagram(Rect bounds, MobaTargetQueryPreview.Result result, SearchQueryTemplateMO template,
            Vector2 aim, Vector2 direction, float extent, Color shapeColor)
        {
            EditorGUI.DrawRect(bounds, new Color(0.11f, 0.14f, 0.19f));
            if (result == null || float.IsInfinity(extent) || float.IsNaN(extent))
            {
                GUI.Label(bounds, "无可绘制样例", EditorStyles.whiteMiniLabel);
                return;
            }
            var scale = (Mathf.Min(bounds.width, bounds.height) * 0.5f - 12f) / extent;
            Vector3 Screen(Vector2 point) => new Vector3(bounds.center.x + point.x * scale, bounds.center.y - point.y * scale, 0f);
            Handles.BeginGUI();
            using (new Handles.DrawingScope(shapeColor))
            {
                foreach (var shape in result.Shapes)
                {
                    var rule = shape.Rule;
                    var center = Screen(shape.Center);
                    var forward = new Vector3(shape.Forward.x, -shape.Forward.y, 0f);
                    var right = new Vector2(shape.Forward.y, -shape.Forward.x);
                    switch ((SearchTargetRuleKind)rule.Kind)
                    {
                        case SearchTargetRuleKind.CircleShape:
                            Handles.DrawWireDisc(center, Vector3.forward, rule.Radius * scale);
                            break;
                        case SearchTargetRuleKind.SectorShape:
                            var halfAngle = Mathf.Min(180f, rule.HalfAngleDeg);
                            var from = Quaternion.AngleAxis(-halfAngle, Vector3.forward) * forward;
                            var to = Quaternion.AngleAxis(halfAngle, Vector3.forward) * forward;
                            Handles.DrawWireArc(center, Vector3.forward, from, 2 * halfAngle, rule.Radius * scale);
                            Handles.DrawLine(center, center + from * (rule.Radius * scale));
                            Handles.DrawLine(center, center + to * (rule.Radius * scale));
                            break;
                        case SearchTargetRuleKind.RectangleShape:
                            var halfWidth = right * (rule.Width * 0.5f);
                            var halfLength = shape.Forward * (rule.Length * 0.5f);
                            Handles.DrawPolyLine(Screen(shape.Center + halfWidth + halfLength), Screen(shape.Center - halfWidth + halfLength),
                                Screen(shape.Center - halfWidth - halfLength), Screen(shape.Center + halfWidth - halfLength),
                                Screen(shape.Center + halfWidth + halfLength));
                            break;
                        case SearchTargetRuleKind.CapsuleShape:
                            var offset = shape.Forward * (rule.Length * 0.5f);
                            var radius = rule.Width * 0.5f;
                            var rim = right * radius;
                            var tangent = new Vector3(right.x, -right.y, 0f);
                            Handles.DrawWireArc(Screen(shape.Center + offset), Vector3.forward, -tangent, 180f, radius * scale);
                            Handles.DrawWireArc(Screen(shape.Center - offset), Vector3.forward, tangent, 180f, radius * scale);
                            Handles.DrawLine(Screen(shape.Center + offset + rim), Screen(shape.Center - offset + rim));
                            Handles.DrawLine(Screen(shape.Center + offset - rim), Screen(shape.Center - offset - rim));
                            break;
                    }
                    Handles.DrawWireDisc(center, Vector3.forward, 3f);
                    DrawArrow(center, forward, 20f);
                }
            }
            using (new Handles.DrawingScope(new Color(0.9f, 0.9f, 0.9f, 0.85f)))
            {
                Handles.DrawDottedLine(Screen(Vector2.zero), Screen(aim), 3f);
                DrawArrow(Screen(aim) - new Vector3(direction.x, -direction.y, 0f) * 12f,
                    new Vector3(direction.x, -direction.y, 0f), 12f);
            }
            Handles.EndGUI();
            foreach (var sample in Samples)
            {
                var at = Screen(sample.Position);
                if (_sampleId == sample.Id) EditorGUI.DrawRect(new Rect(at.x - 6f, at.y - 6f, 12f, 12f), Color.white);
                EditorGUI.DrawRect(new Rect(at.x - 4f, at.y - 4f, 8f, 8f), Status(result, template, sample.Id).Color);
                GUI.Label(new Rect(at.x + 5f, at.y - 10f, 22f, 18f), sample.Id.ToString(), EditorStyles.whiteMiniLabel);
            }
        }

        private static void DrawArrow(Vector3 origin, Vector3 forward, float length)
        {
            var tip = origin + forward * length;
            var basePoint = tip - forward * 5f;
            var wing = new Vector3(-forward.y, forward.x, 0f) * 3f;
            Handles.DrawLine(origin, tip);
            Handles.DrawPolyLine(basePoint + wing, tip, basePoint - wing);
        }
    }
}

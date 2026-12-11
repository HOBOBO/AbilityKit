using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using UnityEditor;
using UnityEngine;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaMotionGroupPreview;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 编辑运动组草稿，并比较同一组样例在源表和草稿策略下的 XZ 轨迹。
    /// </summary>
    internal sealed class MobaMotionGroupPanel
    {
        private static readonly string[] Modes = { "叠加", "同组择优", "同组择优 + 压制指定组" };
        private static readonly string[] Scenarios = { "只跑当前组", "同组并行", "指定组并行" };
        private static readonly Color DraftColor = new Color(0.30f, 0.81f, 1f);
        private static readonly Color SourceColor = new Color(1f, 0.72f, 0.37f);
        private Frame[] _baseline;
        private Frame[] _draft;
        private MotionGroupMO[] _sourceGroups;
        private MotionGroupMO[] _draftGroups;
        private string _sourceError;
        private string _draftError;
        private bool _initialized;
        private int _otherId;
        private int _frame = SampleRate;
        private float _heading = 90f;
        private float _speed = 4f;
        private float _duration = 1f;
        private bool _overridePriority;
        private int _otherPriority = 10;
        private bool _showSuppressed;

        internal bool IsValid => _draftGroups != null;

        internal void Draw(MobaMappedWorkbook book, MobaMappedWorkbook.Row row, string[] values)
        {
            var selectedId = int.Parse(row.Key, CultureInfo.InvariantCulture);
            var otherRows = book.Rows.Select(item => (Id: int.Parse(item.Key, CultureInfo.InvariantCulture), Label: $"#{item.Key} {item.Values[Name]}")).ToArray();
            EditorGUI.BeginChangeCheck();
            DrawEditor(book, row, values);
            var edited = EditorGUI.EndChangeCheck();
            if (!_initialized) _sourceGroups = LoadGroups(book, null, null, out _sourceError);
            if (!_initialized || edited) _draftGroups = LoadGroups(book, row, values, out _draftError);
            var previousOther = _otherId;
            DrawRelations(selectedId, otherRows);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("轨迹对照 · XZ 平面", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var options = otherRows.Where(item => item.Id != selectedId).ToArray();
            var scenario = _otherId == 0 ? 0 : _otherId == selectedId ? 1 : 2;
            var next = EditorGUILayout.Popup("对照样例", scenario, options.Length > 0 ? Scenarios : Scenarios.Take(2).ToArray());
            if (next != scenario)
                _otherId = next == 0 ? 0 : next == 1 ? selectedId : PreferredGroup(selectedId, options[0].Id);
            if (next == 2)
            {
                var current = Mathf.Max(0, Array.FindIndex(options, item => item.Id == _otherId));
                _otherId = options[EditorGUILayout.Popup("并行运动组", current, options.Select(item => item.Label).ToArray())].Id;
            }
            _heading = EditorGUILayout.Slider("当前样例方向（度）", _heading, -180f, 180f);
            _speed = EditorGUILayout.Slider("当前样例速度（单位/秒）", _speed, 0.25f, 12f);
            _duration = EditorGUILayout.Slider("当前样例时长（秒）", _duration, 0.25f, 3f);
            if (_otherId != 0)
            {
                EditorGUILayout.LabelField("并行样例沿 +Z 移动，2 单位/秒，持续 3 秒。", EditorStyles.miniLabel);
                _overridePriority = EditorGUILayout.Toggle("覆盖并行样例优先级", _overridePriority);
                if (_overridePriority) _otherPriority = EditorGUILayout.IntField("并行样例优先级", _otherPriority);
            }
            if (EditorGUI.EndChangeCheck() || edited || !_initialized || previousOther != _otherId) Rebuild(selectedId);
            _initialized = true;

            if (_sourceError != null) EditorGUILayout.HelpBox($"源表：{_sourceError}", MessageType.Warning);
            if (_draftError != null) EditorGUILayout.HelpBox($"草稿：{_draftError}", MessageType.Error);
            if (_draft == null && _baseline == null) return;

            _frame = EditorGUILayout.IntSlider("查看样例帧", _frame, 0, FrameCount);
            DrawTrajectory();
            EditorGUILayout.LabelField($"第 {_frame} 帧 · {_frame / (float)SampleRate:0.00} 秒　橙：源表　蓝：草稿", EditorStyles.miniLabel);
            if (_baseline != null) DescribeFrame("源表", _baseline[_frame]);
            if (_draft != null) DescribeFrame("草稿", _draft[_frame]);
            EditorGUILayout.HelpBox("两条轨迹使用同一组固定速度样例；预览控件不写表。未模拟地图碰撞、寻路、跳跃高度或技能条件。编辑该组会影响所有引用它的移动来源。", MessageType.Info);
        }

        private int PreferredGroup(int selectedId, int fallback)
        {
            var groups = _draftGroups ?? _sourceGroups;
            if (groups == null) return fallback;
            var relations = Relations(groups, selectedId).OrderByDescending(relation => relation.EnabledByDefault);
            var suggested = relations.Select(relation => relation.OtherId).FirstOrDefault();
            return suggested != 0 ? suggested : fallback;
        }

        private void DrawRelations(int selectedId, (int Id, string Label)[] rows)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("配置压制关系 · 源表 → 草稿", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("反映组的默认组合方式；实战仍取决于运行时运动来源和竞争结果。", EditorStyles.wordWrappedMiniLabel);
            var source = _sourceGroups == null ? null : Relations(_sourceGroups, selectedId).ToDictionary(edge => (edge.OtherId, edge.Incoming), edge => edge.EnabledByDefault);
            var draft = _draftGroups == null ? null : Relations(_draftGroups, selectedId).ToDictionary(edge => (edge.OtherId, edge.Incoming), edge => edge.EnabledByDefault);
            if (source == null && draft == null) return;
            DrawDirection(false, "当前组压制");
            DrawDirection(true, "压制当前组");

            void DrawDirection(bool incoming, string title)
            {
                EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
                var found = false;
                foreach (var row in rows)
                {
                    var key = (row.Id, incoming);
                    if (source?.ContainsKey(key) != true && draft?.ContainsKey(key) != true) continue;
                    found = true;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"{row.Label}　{State(source)} → {State(draft)}", EditorStyles.wordWrappedLabel);
                        if (GUILayout.Button("试跑", EditorStyles.miniButton, GUILayout.Width(52f))) _otherId = row.Id;
                    }

                    string State(Dictionary<(int, bool), bool> lookup) => lookup == null ? "不可读"
                        : !lookup.TryGetValue(key, out var enabled) ? "未配置" : enabled ? "默认方式启用" : "已配置，默认方式不启用";
                }
                if (!found) EditorGUILayout.LabelField("无已知配置关系", EditorStyles.miniLabel);
            }
        }

        private void DrawEditor(MobaMappedWorkbook book, MobaMappedWorkbook.Row row, string[] values)
        {
            for (var index = 0; index < values.Length; index++)
            {
                var field = book.Definition.Fields[index];
                using (new EditorGUI.DisabledScope(!field.Editable))
                {
                    switch (index)
                    {
                        case Key:
                            EditorGUILayout.LabelField(field.Label, values[index]);
                            break;
                        case Stacking:
                            if (!int.TryParse(values[index], out var mode) || mode < 0 || mode >= Modes.Length)
                                values[index] = EditorGUILayout.TextField(field.Label, values[index]);
                            else
                                values[index] = EditorGUILayout.Popup(field.Label, mode, Modes).ToString(CultureInfo.InvariantCulture);
                            break;
                        case Suppressed:
                            values[index] = DrawSuppressedGroups(book, row, values[index]);
                            break;
                        default:
                            values[index] = EditorGUILayout.TextField(new GUIContent(field.Label, field.Column), values[index]);
                            break;
                    }
                }
            }

            if (int.TryParse(values[Stacking], out var stacking) && stacking != (int)MotionStacking.OverrideLowerPriority &&
                !string.IsNullOrWhiteSpace(values[Suppressed]))
                EditorGUILayout.HelpBox("当前组合方式不会触发跨组压制；列表会保留。", MessageType.Info);
        }

        private string DrawSuppressedGroups(MobaMappedWorkbook book, MobaMappedWorkbook.Row row, string value)
        {
            int[] ids;
            try { ids = MobaMappedWorkbook.ParseIntegerList(value); }
            catch (Exception error) when (error is FormatException or OverflowException)
            {
                return EditorGUILayout.TextField("压制组原值（待修复）", value);
            }

            var options = book.Rows.Where(item => item != row).Select(item =>
                (Id: int.Parse(item.Key, CultureInfo.InvariantCulture), Name: item.Values[Name])).ToArray();
            if (ids.Distinct().Count() != ids.Length || ids.Any(id => !options.Any(option => option.Id == id)))
                return EditorGUILayout.TextField("压制组原值（待修复）", value);

            _showSuppressed = EditorGUILayout.Foldout(_showSuppressed, $"压制的组（{ids.Length}）", true);
            if (ids.Length > 0)
                EditorGUILayout.LabelField(string.Join(" · ", options.Where(option => ids.Contains(option.Id))
                    .Select(option => $"{option.Name} #{option.Id}")), EditorStyles.wordWrappedMiniLabel);
            if (!_showSuppressed) return value;
            var selected = ids.ToList();
            foreach (var option in options)
            {
                var active = selected.Contains(option.Id);
                var next = EditorGUILayout.ToggleLeft($"{option.Name}  #{option.Id}", active);
                if (next && !active) selected.Add(option.Id);
                else if (!next && active) selected.Remove(option.Id);
            }
            return selected.SequenceEqual(ids) ? value : string.Join(",", selected.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        }

        private static MotionGroupMO[] LoadGroups(MobaMappedWorkbook book, MobaMappedWorkbook.Row row, string[] values, out string diagnostic)
        {
            diagnostic = null;
            try
            {
                return ReadGroups(book, row, values);
            }
            catch (Exception error) when (error is FormatException or OverflowException or System.IO.InvalidDataException)
            {
                diagnostic = error.Message;
                return null;
            }
        }

        private void Rebuild(int selectedId)
        {
            var radians = _heading * Mathf.Deg2Rad;
            var velocity = new Vec3(Mathf.Sin(radians) * _speed, 0f, Mathf.Cos(radians) * _speed);
            var overridePriority = _overridePriority ? _otherPriority : (int?)null;
            _draft = _draftGroups == null ? null : Run(_draftGroups, selectedId, _otherId, velocity, _duration, overridePriority);
            _baseline = _sourceGroups == null ? null : Run(_sourceGroups, selectedId, _otherId, velocity, _duration, overridePriority);
        }

        private void DescribeFrame(string label, Frame frame)
        {
            var description = $"{label}  X {frame.Position.X:0.00} / Z {frame.Position.Z:0.00}";
            if (_frame > 0)
            {
                description += $"　当前：{Describe(frame.Selected)}";
                if (_otherId != 0) description += $"　并行：{Describe(frame.Other)}";
            }
            EditorGUILayout.LabelField(description, EditorStyles.wordWrappedMiniLabel);
        }

        private static string Describe(SourceState state) => state switch
        {
            SourceState.Moving => "推进",
            SourceState.Paused => "未推进（被压制或同组落选）",
            _ => "已结束"
        };

        private void DrawTrajectory()
        {
            var rect = GUILayoutUtility.GetRect(1f, 204f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect, new Color(0.11f, 0.14f, 0.19f));
            var min = Vector2.zero;
            var max = Vector2.zero;
            foreach (var frame in (_baseline ?? Array.Empty<Frame>()).Concat(_draft ?? Array.Empty<Frame>()))
            {
                var point = new Vector2(frame.Position.X, frame.Position.Z);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var center = (min + max) * 0.5f;
            var size = Vector2.Max(max - min, Vector2.one);
            var scale = Mathf.Min((rect.width - 36f) / size.x, (rect.height - 36f) / size.y);
            Vector3 Screen(Vec3 point) => new Vector3(rect.center.x + (point.X - center.x) * scale, rect.center.y - (point.Z - center.y) * scale, 0);

            Handles.BeginGUI();
            using (new Handles.DrawingScope(new Color(0.37f, 0.43f, 0.50f)))
            {
                var origin = Screen(Vec3.Zero);
                Handles.DrawLine(new Vector3(rect.xMin + 8f, origin.y), new Vector3(rect.xMax - 8f, origin.y));
                Handles.DrawLine(new Vector3(origin.x, rect.yMin + 8f), new Vector3(origin.x, rect.yMax - 8f));
            }
            if (_baseline != null) DrawPath(_baseline, SourceColor, 5f);
            if (_draft != null) DrawPath(_draft, DraftColor, 2f);
            if (_baseline != null) DrawMarker(_baseline[_frame], SourceColor, 7f);
            if (_draft != null) DrawMarker(_draft[_frame], DraftColor, 4f);
            Handles.EndGUI();

            void DrawPath(Frame[] frames, Color color, float width)
            {
                using (new Handles.DrawingScope(color))
                    Handles.DrawAAPolyLine(width, frames.Select(frame => Screen(frame.Position)).ToArray());
            }

            void DrawMarker(Frame frame, Color color, float radius)
            {
                using (new Handles.DrawingScope(color)) Handles.DrawSolidDisc(Screen(frame.Position), Vector3.forward, radius);
            }
        }
    }
}

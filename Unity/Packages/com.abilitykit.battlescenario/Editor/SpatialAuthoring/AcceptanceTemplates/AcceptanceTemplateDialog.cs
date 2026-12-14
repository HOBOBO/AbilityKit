#if UNITY_EDITOR
#nullable enable
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 在原验收模板入口中浏览只读的空间配置，确认后才交给用例编辑器。
    /// </summary>
    internal sealed class AcceptanceTemplateDialog : EditorWindow
    {
        private BattleScenarioWindow? _owner;
        private BattleScenarioAcceptanceTemplate[] _templates = Array.Empty<BattleScenarioAcceptanceTemplate>();
        private string[] _titles = Array.Empty<string>();
        private int _selection;
        private AcceptanceTemplatePreview? _preview;
        private SpatialViewport? _viewport;
        private SpatialTimeline _timeline = new SpatialTimeline();
        private SpatialInput? _input;
        private float _detailsScrollY;
        private string? _error;

        internal void Initialize(BattleScenarioWindow owner, BattleScenarioAcceptanceTemplate[] templates)
        {
            _owner = owner;
            _templates = templates;
            _titles = templates.Select(template => template.Title).ToArray();
            Refresh();
        }

        private void Refresh()
        {
            _preview = null;
            _input = null;
            _error = null;
            _detailsScrollY = 0;
            _viewport?.Cancel();
            _timeline.Cancel();
            _timeline = new SpatialTimeline();
            if (_owner == null || _templates.Length == 0) return;
            try
            {
                var preview = _owner.PrepareAcceptancePreview(_templates[_selection]);
                _preview = preview;
                _viewport?.Frame(preview.Spatial);
                _input = preview.Spatial.Inputs.OrderBy(input => input.Time).FirstOrDefault();
                if (_input != null) _timeline.RevealInput(_input);
            }
            catch (Exception error) { _error = error.Message; }
        }

        private void OnGUI()
        {
            if (_owner == null || _templates.Length == 0)
            {
                EditorGUILayout.HelpBox("请从用例编辑器打开可用的验收模板。", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("验收模板", EditorStyles.miniBoldLabel, GUILayout.Width(61));
                var next = EditorGUILayout.Popup(_selection, _titles, EditorStyles.toolbarPopup);
                var refresh = GUILayout.Button("刷新预览", EditorStyles.toolbarButton, GUILayout.Width(69));
                if (next != _selection || refresh)
                {
                    _selection = next;
                    Refresh();
                    Repaint();
                    GUIUtility.ExitGUI();
                }
            }

            var template = _templates[_selection];
            if (_preview is { } preview)
            {
                var height = Mathf.Max(190, position.height - 225f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawViewport(preview, height);
                    DrawDetails(template, preview, height);
                }
                _timeline.Draw(165, preview.Spatial, _input, item => item.Key, input => _input = input,
                    add: null, duplicate: null, repaint: Repaint);
            }
            else DrawDetails(template, null, Mathf.Max(190, position.height - 115));

            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(_error)) EditorGUILayout.HelpBox(_error, MessageType.Error);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("浏览不改草稿；生成后可撤销。", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("关闭", EditorStyles.toolbarButton, GUILayout.Width(48))) Close();
                using (new EditorGUI.DisabledScope(_preview == null))
                {
                    if (GUILayout.Button("生成用例草稿", EditorStyles.toolbarButton, GUILayout.Width(103)) && _preview is { } confirmed)
                    {
                        try { _owner.CreateDraftFromAcceptancePreview(confirmed); Close(); }
                        catch (Exception error) { _error = error.Message; }
                    }
                }
            }
        }

        private void DrawViewport(AcceptanceTemplatePreview preview, float height)
        {
            var draft = preview.Spatial;
            var viewport = _viewport ??= new SpatialViewport();
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Height(height), GUILayout.ExpandWidth(true));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("场景配置 · 只读", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("全景", EditorStyles.toolbarButton, GUILayout.Width(42))) viewport.Frame(draft);
            }
            var region = GUILayoutUtility.GetRect(180, height - 44, GUILayout.ExpandWidth(true));
            viewport.Draw(region, draft, true, SpatialTool.Point, draft.Actor(_input?.Actor)?.Block, _input, 0,
                _ => { }, Repaint, _timeline.PreviewCursor, _timeline.PreviewTime, nearby: true, selectInput: input =>
                {
                    _input = input;
                    _timeline.RevealInput(input);
                }, readOnly: true);
            GUILayout.Label($"{_timeline.PreviewCursor} ms · 配置参考站位，非运行结果", EditorStyles.miniLabel);
        }

        private void DrawDetails(BattleScenarioAcceptanceTemplate template, AcceptanceTemplatePreview? preview, float height)
        {
            var width = preview == null ? position.width - 8 : Mathf.Clamp(position.width * .32f, 205f, 310f);
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width), GUILayout.Height(height));
            GUILayout.Label("模板说明", EditorStyles.boldLabel);
            var scrollbar = GUI.skin.verticalScrollbar;
            var contentWidth = width - EditorStyles.helpBox.padding.horizontal - scrollbar.fixedWidth - scrollbar.margin.left;
            using var scroll = new GUILayout.ScrollViewScope(new Vector2(0, _detailsScrollY), false, false, GUIStyle.none, scrollbar);
            _detailsScrollY = scroll.scrollPosition.y;
            using var content = new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Max(1, contentWidth)), GUILayout.ExpandWidth(false));
            if (preview != null)
            {
                var scenario = preview.Scenario;
                GUILayout.Label($"{scenario.Actors.Count} 个角色 · {scenario.Obstacles.Count} 个障碍 · {scenario.Timeline.Count} 条输入", EditorStyles.wordWrappedMiniLabel);
                if (scenario.Commands.Count > 0)
                    GUILayout.Label($"另有 {scenario.Commands.Count} 条扩展命令，未投影到场景。", EditorStyles.wordWrappedMiniLabel);
            }
            Detail("场景", template.Scene);
            Detail("操作", template.Input);
            Detail("预期结果（未运行）", template.ExpectedResult);
            if (_input is { } input)
                Detail("当前输入", $"{input.Time} ms · {input.Actor ?? "全局"} · {SpatialTimeline.Label(input)}");
        }

        private static void Detail(string label, string text)
        {
            GUILayout.Label(label, EditorStyles.miniBoldLabel);
            GUILayout.Label(text, EditorStyles.wordWrappedLabel);
        }

        private void OnDisable()
        {
            _timeline.Cancel();
            _viewport?.Dispose();
            _viewport = null;
        }
    }
}
#endif

using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 汇总离线执行结果的共用视觉表达，不以颜色替代状态文案。
    /// </summary>
    internal static class BattleAnalysisVisuals
    {
        internal enum Tone { Neutral, Focus, Attention, Error, Success }

        private static GUIStyle _heading;
        private static GUIStyle _tag;

        internal static string Status(string status) => status switch
        {
            "passed" => "断言通过", "failed" => "断言失败", "error" => "运行错误",
            "no-assertions" => "无断言", _ => "未知"
        };

        internal static Tone StatusTone(string status) => status switch
        {
            "passed" => Tone.Success,
            "failed" => Tone.Attention,
            "error" => Tone.Error,
            _ => Tone.Neutral
        };

        internal static string Verdict(string status) => string.IsNullOrEmpty(status) ? "未提供验收结果" : Status(status);

        internal static bool NeedsAttention(string status) => StatusTone(status) is Tone.Attention or Tone.Error;

        internal static int ResultPriority(string status, bool updated) => status == "error" ? 0 :
            NeedsAttention(status) ? 1 : !updated ? 2 : 3;

        private static Color Accent(Tone tone) => tone switch
        {
            Tone.Focus => new Color(0.25f, 0.57f, 0.90f),
            Tone.Success => new Color(0.25f, 0.67f, 0.46f),
            Tone.Attention => new Color(0.87f, 0.61f, 0.24f),
            Tone.Error => new Color(0.82f, 0.34f, 0.38f),
            _ => new Color(0.46f, 0.53f, 0.61f)
        };

        internal static void DrawHeading(string text)
        {
            _heading ??= new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 15, fontStyle = FontStyle.Bold };
            GUILayout.Label(text, _heading, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
        }

        internal static void DrawTag(string text, Tone tone, string tooltip = null)
        {
            _tag ??= new GUIStyle(EditorStyles.miniBoldLabel) { padding = new RectOffset(7, 7, 2, 2) };
            var content = new GUIContent(text, tooltip);
            var rect = GUILayoutUtility.GetRect(content, _tag, GUILayout.ExpandWidth(false));
            if (Event.current.type == EventType.Repaint)
            {
                var accent = Accent(tone);
                accent.a = EditorGUIUtility.isProSkin ? 0.29f : 0.22f;
                EditorGUI.DrawRect(rect, accent);
            }
            GUI.Label(rect, content, _tag);
        }

        internal static bool PrimaryButton(GUIContent label, params GUILayoutOption[] options)
        {
            var previous = GUI.backgroundColor;
            try
            {
                if (GUI.enabled)
                    GUI.backgroundColor = previous * (EditorGUIUtility.isProSkin
                        ? new Color(0.63f, 0.82f, 1f) : new Color(0.72f, 0.88f, 1f));
                return GUILayout.Button(label, options);
            }
            finally { GUI.backgroundColor = previous; }
        }

        internal static void DrawMarker(string status) => DrawMarker(StatusTone(status));

        internal static void DrawMarker(Tone tone)
        {
            var slot = GUILayoutUtility.GetRect(5f, EditorGUIUtility.singleLineHeight, GUILayout.Width(5f));
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(slot.x, slot.y + 3f, slot.width, slot.height - 6f), Accent(tone));
        }

        internal static void DrawOutcomeBar(int total, int passed, int failed, int errors, int noAssertions)
        {
            var bar = GUILayoutUtility.GetRect(0f, 6f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(bar, EditorGUIUtility.isProSkin ? new Color(0.23f, 0.25f, 0.28f) : new Color(0.75f, 0.77f, 0.79f));
            if (total <= 0) return;

            var offset = bar.x;
            DrawSegment(bar, total, errors, "error", ref offset);
            DrawSegment(bar, total, failed, "failed", ref offset);
            DrawSegment(bar, total, passed, "passed", ref offset);
            DrawSegment(bar, total, noAssertions, "no-assertions", ref offset);
        }

        private static void DrawSegment(Rect bar, int total, int count, string status, ref float offset)
        {
            var width = Mathf.Min(bar.xMax - offset, bar.width * Mathf.Clamp01((float)count / total));
            if (width <= 0f) return;
            EditorGUI.DrawRect(new Rect(offset, bar.y, width, bar.height), Accent(StatusTone(status)));
            offset += width;
        }
    }
}

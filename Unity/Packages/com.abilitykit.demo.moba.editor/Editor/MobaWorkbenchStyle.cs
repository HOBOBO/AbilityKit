using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Demo.Moba.Editor
{
    /// <summary>
    /// MOBA 工具共用的窗口表面、主次按钮和状态色；不包含业务布局或操作。
    /// </summary>
    internal static class MobaWorkbenchStyle
    {
        internal static readonly Color DarkPanel = new Color32(30, 36, 46, 255);
        internal static readonly Color DarkSurface = new Color32(39, 48, 61, 255);
        internal static readonly Color DarkBorder = new Color32(57, 70, 86, 255);
        internal static readonly Color DarkText = new Color32(231, 237, 246, 255);
        internal static readonly Color DarkMuted = new Color32(169, 186, 203, 255);
        internal static readonly Color DarkAccent = new Color32(96, 214, 234, 255);
        internal static readonly Color DarkWarning = new Color32(248, 187, 111, 255);

        private static Color Panel => Pick(DarkPanel, new Color32(231, 238, 245, 255));
        private static Color Surface => Pick(DarkSurface, new Color32(247, 250, 253, 255));
        private static Color Border => Pick(DarkBorder, new Color32(159, 177, 194, 255));
        private static Color Text => Pick(DarkText, new Color32(26, 39, 54, 255));
        private static Color Muted => Pick(DarkMuted, new Color32(59, 79, 99, 255));
        private static Color Accent => Pick(DarkAccent, new Color32(0, 100, 122, 255));
        private static Color Warning => Pick(DarkWarning, new Color32(135, 69, 12, 255));
        private static Color PrimaryText => Pick(DarkPanel, Color.white);
        private static Color Pick(Color dark, Color light) => EditorGUIUtility.isProSkin ? dark : light;

        internal static void StyleBar(VisualElement element, bool footer = false)
        {
            element.style.backgroundColor = Panel;
            element.style.color = Text;
            if (footer)
            {
                element.style.borderTopWidth = 1;
                element.style.borderTopColor = Border;
            }
            else
            {
                element.style.borderLeftWidth = 3;
                element.style.borderLeftColor = Accent;
            }
        }

        internal static Button ActionButton(Action action, string label, string tooltip = null, bool primary = false)
        {
            var button = new Button(action) { text = label, tooltip = tooltip };
            var style = button.style;
            style.minHeight = 24;
            style.paddingLeft = style.paddingRight = 9;
            style.marginTop = style.marginBottom = 3;
            style.flexShrink = 0;
            style.backgroundImage = StyleKeyword.None;
            style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = Border;
            button.EnableInClassList("moba-workbench-primary", primary);
            SetSelected(button, false);
            button.RegisterCallback<PointerEnterEvent>(_ => TintButton(button, true));
            button.RegisterCallback<PointerLeaveEvent>(_ => TintButton(button, false));
            button.RegisterCallback<FocusInEvent>(_ => SetFocusBorder(true));
            button.RegisterCallback<FocusOutEvent>(_ => SetFocusBorder(false));
            return button;

            void SetFocusBorder(bool focused) => style.borderLeftColor = style.borderRightColor = style.borderTopColor =
                style.borderBottomColor = focused ? Accent : Border;
        }

        internal static void SetSelected(Button button, bool selected)
        {
            button.EnableInClassList("moba-workbench-selected", selected);
            TintButton(button, false);
        }

        private static void TintButton(Button button, bool hover)
        {
            var primary = button.ClassListContains("moba-workbench-primary");
            var selected = button.ClassListContains("moba-workbench-selected");
            var fill = primary ? Accent : selected ? Color.Lerp(Surface, Accent, .24f) : Surface;
            button.style.backgroundColor = hover && button.enabledInHierarchy ? Color.Lerp(fill, Text, .13f) : fill;
            button.style.color = primary ? PrimaryText : Text;
            button.style.unityFontStyleAndWeight = primary || selected ? FontStyle.Bold : FontStyle.Normal;
        }

        internal static void StyleStatus(Label label, bool attention = false, bool muted = false)
        {
            var ink = attention ? Warning : muted ? Muted : Accent;
            label.style.color = ink;
            label.style.backgroundColor = Color.Lerp(Panel, ink, .14f);
            label.style.paddingLeft = label.style.paddingRight = 7;
            label.style.paddingTop = label.style.paddingBottom = 3;
            label.style.marginBottom = 3;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
        }

        private static GUIStyle _bar, _primary, _secondary, _status, _notice, _title;
        private static readonly List<Texture2D> Textures = new();

        internal static GUIStyle Bar => _bar ??= new GUIStyle(GUIStyle.none)
        {
            normal = { background = Pixel(Panel) },
            padding = new RectOffset(8, 8, 5, 5),
            margin = new RectOffset(0, 0, 2, 2),
        };

        internal static GUIStyle Title => _title ??= new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 13, clipping = TextClipping.Clip, normal = { textColor = Text },
        };

        internal static GUIStyle Status(bool attention = false) => attention
            ? _notice ??= StatusStyle(Warning) : _status ??= StatusStyle(Accent);

        internal static bool Button(string text, string tooltip = null, bool primary = false, params GUILayoutOption[] options)
        {
            var style = primary ? (_primary ??= ButtonStyle(Accent, PrimaryText)) : (_secondary ??= ButtonStyle(Surface, Text));
            return GUILayout.Button(new GUIContent(text, tooltip), style, options);
        }

        private static GUIStyle StatusStyle(Color ink) => new GUIStyle(EditorStyles.miniBoldLabel)
        {
            padding = new RectOffset(6, 6, 3, 3),
            normal = { textColor = ink, background = Pixel(Color.Lerp(Panel, ink, .14f)) },
        };

        private static GUIStyle ButtonStyle(Color fill, Color ink) => new GUIStyle(EditorStyles.miniButton)
        {
            border = new RectOffset(), fixedHeight = 24, padding = new RectOffset(7, 7, 0, 0),
            clipping = TextClipping.Clip,
            normal = { background = Pixel(fill), textColor = ink },
            hover = { background = Pixel(Color.Lerp(fill, Text, .16f)), textColor = ink },
            active = { background = Pixel(Color.Lerp(fill, Panel, .25f)), textColor = ink },
            focused = { background = Pixel(Color.Lerp(fill, Accent, .24f)), textColor = ink },
        };

        private static Texture2D Pixel(Color color)
        {
            if (Textures.Count == 0) AssemblyReloadEvents.beforeAssemblyReload += ReleaseTextures;
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave, name = "MOBA workbench style" };
            texture.SetPixel(0, 0, color);
            texture.Apply(false, true);
            Textures.Add(texture);
            return texture;
        }

        private static void ReleaseTextures()
        {
            foreach (var texture in Textures) UnityEngine.Object.DestroyImmediate(texture);
            Textures.Clear();
        }
    }
}

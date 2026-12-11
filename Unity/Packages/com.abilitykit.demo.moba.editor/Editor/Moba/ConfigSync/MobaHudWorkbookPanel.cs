using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaHudWorkbook;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 对照源行和草稿的 HUD 样例，不依赖战斗场景或运行时数据加载。
    /// </summary>
    internal sealed class MobaHudWorkbookPanel
    {
        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

        internal bool IsPreviewLoading => AssetPreview.IsLoadingAssetPreviews();

        internal void InvalidateLookup() => _sprites.Clear();

        internal bool HasSprite(string key) => SpriteFor(key) != null;

        private Sprite SpriteFor(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (!_sprites.TryGetValue(key, out var sprite))
                _sprites[key] = sprite = MobaWorkbookResourceField.Resolve(key, typeof(Sprite)) as Sprite;
            return sprite;
        }

        internal void Draw(MobaMappedWorkbook.Table table, string[] source, string[] draft)
        {
            EditorGUILayout.LabelField(table.Id == BuffTable ? "HUD 徽章对照" : "表现通道对照", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(table.Id == BuffTable ? "样例：剩余 4 秒、3 层；不改变 Excel 或战斗状态。"
                : "仅预览表现配置，不改变玩法标签，也不播放特效。", EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawCard("源表", table, source);
                DrawCard("草稿", table, draft);
            }
        }

        private void DrawCard(string title, MobaMappedWorkbook.Table table, string[] values)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.MinWidth(125), GUILayout.ExpandWidth(true)))
            {
                EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
                if (table.Id == BuffTable) DrawBuff(table, values);
                else DrawTag(table, values);
            }
        }

        private void DrawBuff(MobaMappedWorkbook.Table table, string[] values)
        {
            var icon = Value(table, values, "IconResource");
            var sprite = SpriteFor(icon);
            var label = BuffLabel(table, values);
            var countdown = ReadSwitch(Value(table, values, "ShowCountdown"));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                var bounds = GUILayoutUtility.GetRect(38f, 38f, GUILayout.Width(38f), GUILayout.Height(38f));
                if (Event.current.type == EventType.Repaint)
                {
                    var image = sprite == null ? null : AssetPreview.GetAssetPreview(sprite);
                    if (image != null) GUI.DrawTexture(bounds, image, ScaleMode.ScaleToFit);
                    else GUI.Box(bounds, sprite != null ? "…" : string.IsNullOrEmpty(icon) ? "无" : "!", EditorStyles.helpBox);
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField(TextOrEmpty(label.Text), EditorStyles.wordWrappedLabel);
                    EditorGUILayout.LabelField(countdown == true ? "4 秒 · ×3" : countdown == false ? "×3" : "倒计时值无效", EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.LabelField($"文案来自：{label.Source}", EditorStyles.wordWrappedMiniLabel);
            if (ReadSwitch(Value(table, values, "ShowDisabledHint")) == true)
                EditorGUILayout.LabelField("不可用提示开启（只读）", EditorStyles.wordWrappedMiniLabel);
        }

        private static void DrawTag(MobaMappedWorkbook.Table table, string[] values)
        {
            var mask = Channels(table, values);
            var visible = ReadSwitch(Value(table, values, "Visible"));
            var hud = TagLabel(table, values, false);
            var head = TagLabel(table, values, true);
            var vfx = Value(table, values, "VfxId");
            DrawChannel("状态栏", Channel.Hud, mask, visible, TextOrEmpty(hud.Text), hud.Source);
            DrawChannel("头顶文字", Channel.HeadText, mask, visible, TextOrEmpty(head.Text), head.Source,
                hasContent: !string.IsNullOrWhiteSpace(head.Text));
            DrawChannel("特效", Channel.Vfx, mask, visible, $"配置 ID：{TextOrEmpty(vfx)}", null,
                hasContent: int.TryParse(vfx, out var vfxId) && vfxId > 0);
        }

        private static void DrawChannel(string label, Channel channel, Channel mask, bool? visible,
            string content, string source, bool hasContent = true)
        {
            var state = visible == null ? "可见性无效" : visible == false ? "已隐藏"
                : (mask & channel) == 0 ? "未启用" : hasContent ? "生效" : "缺少内容";
            EditorGUILayout.LabelField($"{label} · {state}", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(source == null ? content : $"{content}（{source}）", EditorStyles.wordWrappedMiniLabel);
        }

        private static string TextOrEmpty(string value) => string.IsNullOrWhiteSpace(value) ? "（空）" : value;
    }
}

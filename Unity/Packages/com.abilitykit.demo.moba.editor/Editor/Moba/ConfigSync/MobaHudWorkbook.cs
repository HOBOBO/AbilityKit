using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从 Excel 映射值投影 HUD 样例，并提供编辑和写入共用的字段诊断。
    /// </summary>
    internal static class MobaHudWorkbook
    {
        internal const string BuffTable = "buff_hud_templates";
        internal const string TagTable = "tag_hud_presentations";

        [Flags]
        internal enum Channel { Hud = 1, HeadText = 2, Vfx = 4 }

        internal static string BatchColumn(string tableId) => tableId switch
        {
            BuffTable => "ShowCountdown",
            TagTable => "Visible",
            _ => null
        };

        internal static int FieldIndex(MobaMappedWorkbook.Table table, string column) =>
            Array.FindIndex(table.Fields, field => field.Column == column);

        internal static string Value(MobaMappedWorkbook.Table table, string[] values, string column)
        {
            var index = FieldIndex(table, column);
            return index < 0 ? string.Empty : values[index];
        }

        internal static bool? ReadSwitch(string value)
        {
            try { return MobaMappedWorkbook.ParseBool(value); }
            catch (InvalidDataException) { return null; }
        }

        internal static (string Text, string Source) BuffLabel(MobaMappedWorkbook.Table table, string[] values)
        {
            var shortName = Value(table, values, "ShortName");
            return string.IsNullOrEmpty(shortName) ? (Value(table, values, "Name"), "名称") : (shortName, "短标签");
        }

        internal static (string Text, string Source) TagLabel(MobaMappedWorkbook.Table table, string[] values, bool head)
        {
            var headText = Value(table, values, "HeadText");
            if (head && !string.IsNullOrWhiteSpace(headText)) return (headText, "头顶文字");
            var displayName = Value(table, values, "DisplayName");
            if (!string.IsNullOrWhiteSpace(displayName)) return (displayName, "显示名称");
            return (Value(table, values, "LocalizationKey"), "本地化键原文");
        }

        internal static Channel Channels(MobaMappedWorkbook.Table table, string[] values) =>
            int.TryParse(Value(table, values, "ChannelMask"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mask) && mask > 0
                ? (Channel)mask : Channel.Hud;

        internal static IEnumerable<(string Column, string Message, bool Blocking)> Issues(
            MobaMappedWorkbook.Table table, string[] before, string[] draft, Func<string, bool> spriteExists = null)
        {
            var changeColumn = BatchColumn(table.Id);
            if (changeColumn == null) yield break;
            var switchValue = Value(table, draft, changeColumn);
            if (!ReadSwitch(switchValue).HasValue) yield return (changeColumn, "开关值无效，请设为开启或关闭。", true);

            if (table.Id == BuffTable)
            {
                if (string.IsNullOrWhiteSpace(Value(table, draft, "Name")))
                    yield return ("Name", "名称不能为空（Luban 发布要求）。", true);
                var key = Value(table, draft, "IconResource");
                if (!string.IsNullOrEmpty(key) && !(spriteExists?.Invoke(key) ?? MobaWorkbookResourceField.Resolve(key, typeof(Sprite)) != null))
                    yield return ("IconResource", "非空图标键无法加载 Sprite；请替换或清除。旧键未修改时可保留。",
                        key != Value(table, before, "IconResource"));
                yield break;
            }

            if (string.IsNullOrWhiteSpace(TagLabel(table, draft, false).Text))
                yield return ("DisplayName", "显示名称和本地化键至少需要一项（Luban 发布要求）。", true);
            if (!string.IsNullOrWhiteSpace(Value(table, draft, "HeadText")) && (Channels(table, draft) & Channel.HeadText) == 0)
                yield return ("HeadText", "头顶文字会保存，但该行未启用头顶文字通道。", false);
        }
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share;
using UnityEngine;

namespace AbilityKit.Game.Platform.Unity.Presentation
{
    /// <summary>
    /// ? HUD ?????? Tag ????????????????????????
    /// </summary>
    internal static class BattleTagPresentationResolver
    {
        private const int TagDefinitionNumericKey = 1;
        private static readonly BattleTagPresentationCatalog TagPresentations =
            BattleTagPresentationCatalog.Load();

        /// <summary>
        /// ??????????????????????
        /// </summary>
        public static bool TryResolveVfx(in PresentationCueData entry, out int vfxId, out int durationMs)
        {
            vfxId = 0;
            durationMs = 0;
            if (!TryResolve(in entry, out var presentation) ||
                (presentation.ChannelMask & (int)BattleTagPresentationChannel.Vfx) == 0)
                return false;
            vfxId = presentation.VfxId;
            durationMs = presentation.VfxDurationMs;
            return vfxId > 0;
        }

        /// <summary>
        /// ? Cue ?????? ID ???????????? ID?
        /// </summary>
        public static bool TryResolve(
            in PresentationCueData entry,
            out BattleTagPresentation presentation)
        {
            presentation = default;
            if (!TryGetTagDefinitionId(in entry, out var definitionId)) return false;
            return TagPresentations.TryGet(definitionId, out presentation);
        }

        private static bool TryGetTagDefinitionId(in PresentationCueData entry, out int definitionId)
        {
            var count = Math.Min(entry.NumericParamKeys?.Count ?? 0,
                entry.NumericParamValues?.Count ?? 0);
            for (var i = 0; i < count; i++)
            {
                if (entry.NumericParamKeys[i] != TagDefinitionNumericKey) continue;
                var value = entry.NumericParamValues[i];
                if (value > 0f && value <= int.MaxValue)
                {
                    definitionId = (int)value;
                    return true;
                }
            }

            var key = entry.InstanceKey;
            if (!string.IsNullOrEmpty(key) && key.StartsWith("tag:", StringComparison.Ordinal))
            {
                var lastSeparator = key.LastIndexOf(':');
                if (lastSeparator >= 0 &&
                    int.TryParse(key.Substring(lastSeparator + 1), out definitionId) &&
                    definitionId > 0)
                    return true;
            }
            definitionId = 0;
            return false;
        }
    }

    /// <summary>
    /// 对应生产标签状态表现表的通道位掩码。
    /// </summary>
    [Flags]
    internal enum BattleTagPresentationChannel
    {
        None = 0,
        HudStatus = 1,
        HeadText = 2,
        Vfx = 4,
    }

    /// <summary>
    /// 读取已发布的 Unity 标签表现表，只向消费者提供可见条目。
    /// </summary>
    internal sealed class BattleTagPresentationCatalog
    {
        private readonly Dictionary<int, BattleTagPresentation> _items;

        private BattleTagPresentationCatalog(Dictionary<int, BattleTagPresentation> items)
        {
            _items = items;
        }

        public static BattleTagPresentationCatalog Load()
        {
            var items = new Dictionary<int, BattleTagPresentation>();
            var asset = Resources.Load<TextAsset>("luban/moba/tag_hud_presentations");
            if (asset == null || string.IsNullOrWhiteSpace(asset.text))
                return new BattleTagPresentationCatalog(items);
            try
            {
                var wrapper = JsonUtility.FromJson<PresentationList>("{\"Items\":" + asset.text + "}");
                if (wrapper?.Items != null)
                    for (var i = 0; i < wrapper.Items.Length; i++)
                    {
                        var row = wrapper.Items[i];
                        if (row == null || row.DefinitionId <= 0) continue;
                        items[row.DefinitionId] = row.ToValue();
                    }
            }
            catch (Exception)
            {
                items.Clear();
            }
            return new BattleTagPresentationCatalog(items);
        }

        public bool TryGet(int definitionId, out BattleTagPresentation presentation)
        {
            return _items.TryGetValue(definitionId, out presentation) && presentation.Visible;
        }

        [Serializable] private sealed class PresentationList { public PresentationRow[] Items; }

        [Serializable] private sealed class PresentationRow
        {
            public int DefinitionId;
            public bool Visible;
            public string DisplayName;
            public string LocalizationKey;
            public float ColorR = 1f;
            public float ColorG = 1f;
            public float ColorB = 1f;
            public float ColorA = 1f;
            public string IconResource;
            public int Priority;
            public string Group;
            public int ChannelMask = (int)BattleTagPresentationChannel.HudStatus;
            public string HeadText;
            public int HeadTextDurationMs;
            public int VfxId;
            public int VfxDurationMs;

            public BattleTagPresentation ToValue() => new BattleTagPresentation(
                DefinitionId, Visible, DisplayName, LocalizationKey,
                ColorR, ColorG, ColorB, ColorA, IconResource, Priority, Group,
                ChannelMask > 0 ? ChannelMask : (int)BattleTagPresentationChannel.HudStatus,
                HeadText, HeadTextDurationMs, VfxId, VfxDurationMs);
        }
    }

    /// <summary>
    /// 一个标签在各表现通道共用的只读配置。
    /// </summary>
    internal readonly struct BattleTagPresentation
    {
        public int DefinitionId { get; }
        public bool Visible { get; }
        public string DisplayName { get; }
        public string LocalizationKey { get; }
        public float ColorR { get; }
        public float ColorG { get; }
        public float ColorB { get; }
        public float ColorA { get; }
        public string IconResource { get; }
        public int Priority { get; }
        public string Group { get; }
        public int ChannelMask { get; }
        public string HeadText { get; }
        public int HeadTextDurationMs { get; }
        public int VfxId { get; }
        public int VfxDurationMs { get; }

        public BattleTagPresentation(int definitionId, bool visible, string displayName, string localizationKey,
            float colorR, float colorG, float colorB, float colorA, string iconResource, int priority, string group,
            int channelMask, string headText, int headTextDurationMs, int vfxId, int vfxDurationMs)
        {
            DefinitionId = definitionId;
            Visible = visible;
            DisplayName = displayName;
            LocalizationKey = localizationKey;
            ColorR = colorR;
            ColorG = colorG;
            ColorB = colorB;
            ColorA = colorA;
            IconResource = iconResource;
            Priority = priority;
            Group = group;
            ChannelMask = channelMask;
            HeadText = headText;
            HeadTextDurationMs = headTextDurationMs;
            VfxId = vfxId;
            VfxDurationMs = vfxDurationMs;
        }
    }
}

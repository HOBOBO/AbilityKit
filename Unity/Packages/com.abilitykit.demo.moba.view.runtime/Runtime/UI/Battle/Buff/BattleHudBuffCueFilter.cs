using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Platform.Unity.Presentation;
using UnityEngine;

namespace AbilityKit.Game.Flow.Battle.Hud
{
    /// <summary>
    /// ?? Buff ? Tag ??? HUD ?????? HUD ?????????????
    /// </summary>
    internal static class BattleHudStatusCueFilter
    {
        public const string BuffOwnerKind = "Buff";
        public const string TagOwnerKind = "Tag";

        public static bool IsBuffCue(in PresentationCueData entry)
        {
            return string.Equals(entry.OwnerKind, BuffOwnerKind, StringComparison.Ordinal) &&
                   entry.TargetActorId > 0 && !string.IsNullOrEmpty(entry.InstanceKey);
        }

        public static bool IsTagCue(in PresentationCueData entry)
        {
            if (entry.Domain != PresentationCueDomain.Tag &&
                !string.Equals(entry.OwnerKind, TagOwnerKind, StringComparison.Ordinal) &&
                !string.Equals(entry.CueKind, TagOwnerKind, StringComparison.Ordinal))
                return false;
            if (entry.TargetActorId <= 0 || string.IsNullOrEmpty(entry.InstanceKey)) return false;
            return BattleTagPresentationResolver.TryResolve(in entry, out var presentation) &&
                   (presentation.ChannelMask & (int)BattleTagPresentationChannel.HudStatus) != 0;
        }

        public static bool IsHudStatusCue(in PresentationCueData entry) =>
            IsBuffCue(in entry) || IsTagCue(in entry);

        public static bool TryResolveHeadText(
            in PresentationCueData entry,
            out string text,
            out Color color,
            out int durationMs)
        {
            text = null;
            color = Color.white;
            durationMs = 0;
            if (!BattleTagPresentationResolver.TryResolve(in entry, out var presentation) ||
                (presentation.ChannelMask & (int)BattleTagPresentationChannel.HeadText) == 0)
                return false;

            text = string.IsNullOrWhiteSpace(presentation.HeadText)
                ? presentation.DisplayName
                : presentation.HeadText;
            if (string.IsNullOrWhiteSpace(text)) text = presentation.LocalizationKey;
            color = new Color(presentation.ColorR, presentation.ColorG, presentation.ColorB, presentation.ColorA);
            durationMs = presentation.HeadTextDurationMs;
            return !string.IsNullOrWhiteSpace(text);
        }

        public static string ResolveTagLabel(in PresentationCueData entry)
        {
            if (BattleTagPresentationResolver.TryResolve(in entry, out var presentation))
            {
                if (!string.IsNullOrWhiteSpace(presentation.DisplayName)) return presentation.DisplayName;
                if (!string.IsNullOrWhiteSpace(presentation.LocalizationKey)) return presentation.LocalizationKey;
            }
            return "状态";
        }

        public static bool IsStatusActiveStage(PresentationCueStage stage)
        {
            var transition = PresentationCueSemantics.Classify(stage);
            return transition == PresentationCueTransition.Start ||
                   transition == PresentationCueTransition.KeepActive;
        }

        public static bool IsStatusRemoveStage(PresentationCueStage stage) =>
            PresentationCueSemantics.Classify(stage) == PresentationCueTransition.Stop;

        public static void CollectStatusCues(
            IReadOnlyList<PresentationCueData> source,
            List<PresentationCueData> buffer)
        {
            if (buffer == null) return;
            buffer.Clear();
            if (source == null) return;
            for (var i = 0; i < source.Count; i++)
            {
                var entry = source[i];
                if (IsHudStatusCue(in entry)) buffer.Add(entry);
            }
        }
    }

    /// <summary>Compatibility facade for existing Buff-named consumers.</summary>
    internal static class BattleHudBuffCueFilter
    {
        public const string BuffOwnerKind = BattleHudStatusCueFilter.BuffOwnerKind;
        public const string TagOwnerKind = BattleHudStatusCueFilter.TagOwnerKind;
        public static bool IsBuffCue(in PresentationCueData entry) => BattleHudStatusCueFilter.IsBuffCue(in entry);
        public static bool IsTagCue(in PresentationCueData entry) => BattleHudStatusCueFilter.IsTagCue(in entry);
        public static bool IsHudStatusCue(in PresentationCueData entry) => BattleHudStatusCueFilter.IsHudStatusCue(in entry);
        public static string ResolveTagLabel(in PresentationCueData entry) => BattleHudStatusCueFilter.ResolveTagLabel(in entry);
        public static bool TryResolveHeadText(in PresentationCueData entry, out string text, out Color color, out int durationMs) =>
            BattleHudStatusCueFilter.TryResolveHeadText(in entry, out text, out color, out durationMs);
        public static bool IsBuffActiveStage(PresentationCueStage stage) => BattleHudStatusCueFilter.IsStatusActiveStage(stage);
        public static bool IsBuffRemoveStage(PresentationCueStage stage) => BattleHudStatusCueFilter.IsStatusRemoveStage(stage);
        public static void CollectBuffCues(IReadOnlyList<PresentationCueData> source, List<PresentationCueData> buffer) =>
            CollectBuffOnly(source, buffer);

        private static void CollectBuffOnly(IReadOnlyList<PresentationCueData> source, List<PresentationCueData> buffer)
        {
            if (buffer == null) return;
            buffer.Clear();
            if (source == null) return;
            for (var i = 0; i < source.Count; i++)
            {
                var entry = source[i];
                if (BattleHudStatusCueFilter.IsBuffCue(in entry)) buffer.Add(entry);
            }
        }
    }

    /// <summary>
    /// Tracks the actors and status keys represented by one active baseline.
    /// Only actors observed in that baseline are reconciled.
    /// </summary>
    internal sealed class BattleHudStatusBaselineSession
    {
        private readonly Dictionary<int, HashSet<string>> _keysByActor =
            new Dictionary<int, HashSet<string>>();
        private readonly HashSet<int> _actors = new HashSet<int>();

        public bool IsActive { get; private set; }
        public IEnumerable<int> Actors => _actors;

        public void Begin()
        {
            _keysByActor.Clear();
            _actors.Clear();
            IsActive = true;
        }

        public void Observe(in PresentationCueData entry)
        {
            if (!IsActive || entry.TargetActorId <= 0) return;
            _actors.Add(entry.TargetActorId);
            if (!BattleHudStatusCueFilter.IsHudStatusCue(in entry) || string.IsNullOrEmpty(entry.InstanceKey)) return;
            if (!_keysByActor.TryGetValue(entry.TargetActorId, out var keys))
                _keysByActor.Add(entry.TargetActorId, keys = new HashSet<string>(StringComparer.Ordinal));
            keys.Add(entry.InstanceKey);
        }

        public bool Contains(int actorId, string instanceKey)
        {
            return _keysByActor.TryGetValue(actorId, out var keys) && keys.Contains(instanceKey);
        }

        public void End(Action<int, ISet<string>> reconcile)
        {
            if (!IsActive) return;
            if (reconcile != null)
            {
                foreach (var actorId in _actors)
                {
                    if (!_keysByActor.TryGetValue(actorId, out var keys))
                        keys = new HashSet<string>(StringComparer.Ordinal);
                    reconcile(actorId, keys);
                }
            }
            _keysByActor.Clear();
            _actors.Clear();
            IsActive = false;
        }
    }
}

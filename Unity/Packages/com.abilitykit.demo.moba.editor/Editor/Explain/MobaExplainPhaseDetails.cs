using System;
using System.Collections.Generic;
using System.IO;
using AbilityKit.Ability.Explain;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 保存一个阶段的只读投影。发布打点为配置事实，编辑源的引用只用于溯源。
    /// </summary>
    internal sealed class MobaExplainPhaseDetails
    {
        internal readonly SkillPhaseType Type;
        internal readonly string PhaseId;
        internal readonly List<Point> Points = new List<Point>();
        internal readonly List<(int TriggerId, string Boundary)> RulePoints = new List<(int, string)>();
        internal string BindingLabel { get; private set; }
        internal string PresentationNote { get; private set; }
        internal SkillAssetDto Presentation { get; private set; }
        internal int? DurationMs { get; private set; }

        internal MobaExplainPhaseDetails(SkillPhaseType type, string phaseId, int? durationMs = null)
        {
            Type = type;
            PhaseId = phaseId;
            DurationMs = durationMs;
        }

        internal void BindTimeline(ExplainNode node, SkillTimelinePhaseDef authored, SkillTimelinePhaseDTO published)
        {
            DurationMs = published.DurationMs;
            if (authored == null)
            {
                BindingLabel = "未定位到作者阶段";
                return;
            }
            if (authored.MobaLogicTimeline == null)
            {
                BindingLabel = "内联（当前作者配置）";
                return;
            }

            const string logicSuffix = ".moba.logic.json";
            var logic = AssetDatabase.GetAssetPath(authored.MobaLogicTimeline);
            if (!logic.EndsWith(logicSuffix, StringComparison.Ordinal))
            {
                BindingLabel = "逻辑导出绑定无效";
                return;
            }
            var stem = logic.Substring(0, logic.Length - logicSuffix.Length);
            var source = stem + ".json";
            if (File.Exists(MobaExplainPublishedContent.Absolute(source)))
            {
                BindingLabel = "ActionEditor 源已关联";
                node.Actions.Add(ExplainAction.Navigate("编辑 ActionEditor 时间轴", MobaExplainWorkbenchTools.Route("timeline", source)));
            }
            else BindingLabel = "已绑定逻辑导出，ActionEditor 源缺失";

            try
            {
                var compiled = MobaActionTimelineCompiler.CompileLogicPhase(authored.MobaLogicTimeline.text);
                if (!SameTimeline(published, compiled))
                {
                    PresentationNote = "绑定的逻辑导出与已发布阶段不一致；不在此叠加演出。";
                    return;
                }
                var presentationPath = MobaExplainPublishedContent.Absolute(stem + ".moba.presentation.json");
                if (!File.Exists(presentationPath))
                {
                    PresentationNote = "没有与该逻辑导出配对的演出导出。";
                    return;
                }
                Presentation = ActionTimelineJson.LoadForRuntime(File.ReadAllText(presentationPath), ActionTimelineRuntimeTypes.Presentation);
            }
            catch (Exception error) when (error is IOException || error is JsonException || error is UnauthorizedAccessException)
            {
                PresentationNote = "无法读取配对导出：" + error.Message;
            }
        }

        internal static bool SameTimeline(SkillTimelinePhaseDTO published, SkillTimelinePhaseDTO compiled) =>
            published.DurationMs == compiled.DurationMs && JToken.DeepEquals(
                JToken.FromObject(published.Events ?? Array.Empty<SkillTimelineEventDTO>()),
                JToken.FromObject(compiled.Events ?? Array.Empty<SkillTimelineEventDTO>()));

        internal readonly struct Point
        {
            internal readonly int AtMs;
            internal readonly int TriggerId;
            internal readonly string Tag;
            internal readonly bool AbortOnFailure;
            internal readonly ExplainNode Trigger;

            internal Point(int atMs, int triggerId, string tag, bool abortOnFailure, ExplainNode trigger)
            {
                AtMs = atMs;
                TriggerId = triggerId;
                Tag = tag;
                AbortOnFailure = abortOnFailure;
                Trigger = trigger;
            }
        }
    }
}

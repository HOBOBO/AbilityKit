using System;
using System.IO;
using System.Linq;
using System.Text;
using AbilityKit.ActionEditorImpl;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 管理一个作者时间轴与其双通道导出的配对；不写 Flow 或发布文件。
    /// </summary>
    internal static class MobaSkillFlowTimelineBinding
    {
        internal const string Folder = MobaExplainPublishedContent.Package + "Resources/moba/action_timeline";
        internal const string LogicSuffix = ".moba.logic.json";
        internal const string PresentationSuffix = ".moba.presentation.json";

        internal static bool IsSourcePath(string path) =>
            path != null && path.StartsWith(Folder + "/", StringComparison.Ordinal) &&
            path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".logic.json", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".presentation.json", StringComparison.OrdinalIgnoreCase) &&
            !path.Contains('\\') && !path.Split('/').Any(part => part is ".." or "." or "");

        internal static string PairedPath(string source, string suffix) => source.Substring(0, source.Length - ".json".Length) + suffix;

        internal static void ValidateSource(string sourceFile)
        {
            var source = JObject.Parse(File.ReadAllText(sourceFile));
            if (source.Value<string>("$type") != typeof(SkillAsset).FullName || source.Value<bool?>("exportMobaRuntime") != true)
                throw new InvalidDataException("请选择已启用 MOBA 双通道导出的 ActionEditor 技能源。");
        }

        internal static string CreateDraft(int flowId, int durationMs)
        {
            var path = $"{Folder}/flow_{flowId}_timeline_{Guid.NewGuid():N}.json";
            WriteDraft(MobaExplainPublishedContent.Absolute(path), durationMs);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        internal static void WriteDraft(string path, int durationMs)
        {
            var draft = new SkillAsset { exportMobaRuntime = true, Length = Math.Max(durationMs, 100) / 1000f };
            draft.RangeMax = draft.ViewTimeMax = Math.Max(draft.Length, 1f);
            var json = NBC.ActionEditor.Json.Serialize(draft);
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("无法序列化 ActionEditor 时间轴草稿。");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(json);
        }

        internal static SkillTimelinePhaseDTO ReadExport(string sourceFile)
        {
            var logic = PairedPath(sourceFile, LogicSuffix);
            var presentation = PairedPath(sourceFile, PresentationSuffix);
            var source = new FileInfo(sourceFile);
            if (!source.Exists) throw new FileNotFoundException("找不到时间轴源。", sourceFile);
            ValidateSource(sourceFile);
            foreach (var path in new[] { logic, presentation })
            {
                var export = new FileInfo(path);
                if (!export.Exists || export.LastWriteTimeUtc < source.LastWriteTimeUtc)
                    throw new InvalidDataException("双通道导出缺失或早于源文件，请在 ActionEditor 保存后重试：" + export.Name);
            }

            var compiled = ActionTimelineJson.LoadForRuntime(File.ReadAllText(logic), ActionTimelineRuntimeTypes.Logic);
            var visuals = ActionTimelineJson.LoadForRuntime(File.ReadAllText(presentation), ActionTimelineRuntimeTypes.Presentation);
            if (compiled.length != visuals.length) throw new InvalidDataException("逻辑与表现导出时长不一致，请重新导出。");
            return MobaActionTimelineCompiler.CompileLogicPhase(compiled);
        }

        internal static bool ApplyBinding(SerializedObject serialized, string stagePath, SkillTimelinePhaseDef expected, TextAsset logic)
        {
            serialized.UpdateIfRequiredOrScript();
            var stage = serialized.FindProperty(stagePath);
            if (stage == null || !ReferenceEquals(stage.managedReferenceValue, expected)) return false;
            var property = stage.FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline));
            if (property.objectReferenceValue == logic) return false;
            property.objectReferenceValue = logic;
            return serialized.ApplyModifiedProperties();
        }

        internal static string DescribeChange(SkillTimelinePhaseDTO before, SkillTimelinePhaseDTO after)
        {
            var oldEvents = before?.Events ?? Array.Empty<SkillTimelineEventDTO>();
            var newEvents = after.Events ?? Array.Empty<SkillTimelineEventDTO>();
            var changed = oldEvents.Length != newEvents.Length || oldEvents.Zip(newEvents, (oldPoint, newPoint) =>
                oldPoint?.AtMs != newPoint?.AtMs || oldPoint?.EffectId != newPoint?.EffectId ||
                oldPoint?.AbortOnFailure != newPoint?.AbortOnFailure || oldPoint?.ExecuteMode != newPoint?.ExecuteMode ||
                oldPoint?.EventTag != newPoint?.EventTag).Any(different => different);
            return $"阶段时长：{before?.DurationMs ?? 0} → {after.DurationMs} ms\n" +
                $"逻辑打点：{oldEvents.Length} → {newEvents.Length} 条（{(changed ? "内容有变化" : "内容一致")}）";
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.View.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Capture = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.Result;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 冻结当前技能绑定的作者 Flow；只在隔离预览的配置加载器中覆盖聚合表对应行。
    /// </summary>
    internal sealed class MobaFlowDraftPreview
    {
        internal const string FlowPath = MobaConfigPaths.DefaultResourcesDir + "/" + MobaConfigPaths.SkillFlowsFile + ".json";
        private readonly int _preCastId;
        private readonly int _castId;
        private readonly Dictionary<int, JToken> _rows;
        internal int SkillId { get; }
        internal string Revision { get; }

        private MobaFlowDraftPreview(int skillId, int preCastId, int castId, Dictionary<int, JToken> rows)
        {
            SkillId = skillId;
            _preCastId = preCastId;
            _castId = castId;
            _rows = rows;
            Revision = MobaSkillFlowRevision.Compute(skillId, preCastId, castId,
                id => new SkillFlowMO(rows[id].ToObject<SkillFlowDTO>()));
        }

        internal static MobaFlowDraftPreview Compile(int skillId, int preCastId, int castId, IEnumerable<SkillFlowDef> authored)
        {
            var ids = new[] { preCastId, castId }.Where(id => id > 0).Distinct().ToArray();
            if (skillId <= 0 || ids.Length == 0) throw new InvalidOperationException("此技能没有可试跑的已发布 Flow 绑定。");
            var source = (authored ?? Array.Empty<SkillFlowDef>()).ToLookup(flow => flow?.Id ?? 0);
            var rows = new Dictionary<int, JToken>();
            foreach (var id in ids)
            {
                var matches = source[id].ToArray();
                if (matches.Length != 1) throw new InvalidDataException($"作者 Flow #{id} 缺失或重复。");
                rows.Add(id, JObject.FromObject(MobaSkillPipelineExporter.CompileFlow(matches[0])));
            }
            return new MobaFlowDraftPreview(skillId, preCastId, castId, rows);
        }

        internal MobaFlowDraftPreview Recompile(IEnumerable<SkillFlowDef> authored) => Compile(SkillId, _preCastId, _castId, authored);

        internal static SkillFlowSO ImportAuthorSource()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset)
                ?? throw new InvalidDataException("找不到 SkillFlowCO 编辑源。");
        }

        internal MobaConfigDatabase LoadCandidate(MobaConfigDatabase baseline, ITextAssetLoader published)
        {
            if (!baseline.TryGetSkill(SkillId, out var skill) || skill.PreCastFlowId != _preCastId || skill.CastFlowId != _castId)
                throw new InvalidDataException("已发布技能的 Flow 绑定已变化，请刷新技能管线后再试跑。");
            if (!published.TryLoadText(FlowPath, out var source)) throw new InvalidDataException("找不到已发布的 Flow 聚合表。");
            var overlay = new FlowOverlay(published, ReplaceRows(source));
            var candidate = new MobaConfigDatabase(textAssetLoader: overlay);
            new LubanGroupsMobaConfigLoadProfile(overlay).Load(candidate);
            if (Revision != MobaSkillFlowRevision.FromLoaded(candidate, SkillId))
                throw new InvalidDataException("试跑加载的 Flow 与请求的作者快照不一致。");
            return candidate;
        }

        internal string ReplaceRows(string source)
        {
            var table = JArray.Parse(source);
            foreach (var pair in _rows)
            {
                var matches = table.OfType<JObject>().Where(row => row.Value<int>("Id") == pair.Key).ToArray();
                if (matches.Length != 1) throw new InvalidDataException($"已发布 Flow #{pair.Key} 缺失或重复。");
                matches[0].Replace(pair.Value.DeepClone());
            }
            return table.ToString(Formatting.None);
        }

        /// <summary>
        /// 除 Flow 聚合表以外，所有配置照常从已发布资源加载。
        /// </summary>
        private sealed class FlowOverlay : ITextAssetLoader
        {
            private readonly ITextAssetLoader _published;
            private readonly string _content;

            internal FlowOverlay(ITextAssetLoader published, string content)
            {
                _published = published;
                _content = content;
            }

            public bool TryLoadText(string path, out string text)
            {
                if (path != FlowPath) return _published.TryLoadText(path, out text);
                text = _content;
                return true;
            }

            public bool TryLoadBytes(string path, out byte[] bytes) => _published.TryLoadBytes(path, out bytes);
        }
    }

    internal sealed partial class MobaSkillPreviewWindow
    {
        private MobaFlowDraftPreview _flowDraft;
        private Capture _draftBaseline;
        private Capture _draftCandidate;
        private string[] _draftHealthChanges = Array.Empty<string>();
        private string _draftReloadError;

        internal static void OpenDraftComparison(MobaFlowDraftPreview draft, string title, string casePath = null, Action returnToExplanation = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var window = GetWindow<MobaSkillPreviewWindow>();
            window.FocusSkill(draft.SkillId, false, title);
            window._returnToExplanation = returnToExplanation;
            window.QueueDraftComparison(draft, casePath ?? window._requestedCasePath ?? window._selection);
            window.Show();
            window.Focus();
        }

        private void QueueDraftComparison(MobaFlowDraftPreview draft, string casePath)
        {
            RequestFocusedRefresh(importBeforeRefresh: false);
            _preview = null;
            _flowDraft = draft;
            _requestedCasePath = string.IsNullOrEmpty(casePath) ? null : casePath;
        }

        private void ReloadDraftComparison()
        {
            var snapshot = _flowDraft;
            var casePath = _selection;
            EditorApplication.delayCall += () =>
            {
                if (this == null || snapshot == null || !ReferenceEquals(snapshot, _flowDraft) || casePath != _selection ||
                    EditorApplication.isPlayingOrWillChangePlaymode) return;

                try
                {
                    var current = snapshot.Recompile(MobaFlowDraftPreview.ImportAuthorSource().dataList);
                    QueueDraftComparison(current, casePath);
                }
                catch (Exception error)
                {
                    _draftReloadError = "未能重跑当前草稿，已有采样未更新：" + error.Message;
                }
                Repaint();
            };
        }

        private void ClearDraftResults()
        {
            _draftBaseline = null;
            _draftCandidate = null;
            _draftHealthChanges = Array.Empty<string>();
            _draftReloadError = null;
        }

        private void LoadDraftComparison(string path)
        {
            var draft = _flowDraft;
            _stage ??= new BattlePreviewStage();
            var results = new ScenarioPreviewCache<(Capture Baseline, Capture Draft)>(1)
                .GetOrCreate(path, (_, scenario) =>
                {
                    var candidate = draft.LoadCandidate(_stage.Configs, new ResourcesTextAssetLoader());
                    return (MobaBattleScenarioCapture.Capture(scenario, _stage.Configs, draft.SkillId),
                        MobaBattleScenarioCapture.Capture(scenario, candidate, draft.SkillId));
                });
            if (results.Draft.FlowRevision != draft.Revision || results.Baseline.FlowRevision == null)
                throw new InvalidDataException("无法核对本次战斗实际加载的 Flow 修订。");

            _stage.Warm(results.Baseline.Timeline);
            _stage.Warm(results.Draft.Timeline);
            LoadPlayback(results.Draft);
            _draftBaseline = results.Baseline;
            _draftCandidate = results.Draft;
            _draftHealthChanges = DescribeHealthChanges(results.Baseline, results.Draft).ToArray();
        }

        private static IEnumerable<string> DescribeHealthChanges(Capture baseline, Capture draft)
        {
            var publishedHealth = SampleHealth(baseline);
            var draftHealth = SampleHealth(draft);
            yield return $"输入拒绝：已发布 {baseline.InputRejections.Count} → 草稿 {draft.InputRejections.Count}";
            foreach (var pair in publishedHealth)
            {
                if (!draftHealth.TryGetValue(pair.Key, out var after) || pair.Value == after) continue;
                var before = pair.Value;
                yield return $"角色 #{pair.Key} · 首次掉血 {Frame(before.FirstLoss)} → {Frame(after.FirstLoss)}" +
                    $" · 末帧 HP {Health(before.EndHp)} → {Health(after.EndHp)}";
            }

            static string Frame(int? frame) => frame.HasValue ? $"F{frame.Value}" : "未采到";
            static string Health(float? health) => health.HasValue ? $"{health.Value:0.##}" : "未投影";

            static Dictionary<int, (int? FirstLoss, float? EndHp)> SampleHealth(Capture track)
            {
                var frames = track.Timeline.Frames;
                var last = frames.Count - 1;
                var health = frames[0].Actors.ToDictionary(actor => actor.Projection.ActorId, actor => actor.Projection.Hp);
                var samples = health.Keys.ToDictionary(id => id, _ => ((int?)null, (float?)null));
                for (var frame = 1; frame <= last; frame++)
                foreach (var actor in frames[frame].Actors)
                {
                    var projection = actor.Projection;
                    if (!health.TryGetValue(projection.ActorId, out var previous)) continue;
                    var (firstLoss, endHp) = samples[projection.ActorId];
                    if (!firstLoss.HasValue && projection.Hp < previous) firstLoss = frame;
                    samples[projection.ActorId] = (firstLoss, frame == last ? projection.Hp : endHp);
                    health[projection.ActorId] = projection.Hp;
                }
                return samples;
            }
        }

        private void DrawDraftComparison()
        {
            EditorGUILayout.LabelField("仅替换本技能绑定的 Flow 行（含共享行）；Trigger、Excel 和表现沿用磁盘产物。不运行正式断言。",
                EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(_refresh || _pending != null || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button(new GUIContent("同一用例重跑草稿", "同步导入已保存资源，重新编译当前 SkillFlowCO（含未保存修改），从头采样两轨；不发布。"),
                        EditorStyles.miniButton)) ReloadDraftComparison();
            if (_draftReloadError != null) EditorGUILayout.HelpBox(_draftReloadError, MessageType.Warning);
            if (_draftCandidate == null) return;
            if (_draftBaseline.FlowRevision == _draftCandidate.FlowRevision)
                EditorGUILayout.LabelField("当前 Flow 与已发布版一致。", EditorStyles.miniLabel);
            if (_focusedResourcesDirty)
                EditorGUILayout.LabelField("项目资源已变动；当前仍显示上次采样，请按需重跑草稿。", EditorStyles.wordWrappedMiniLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawTrack("已发布", _draftBaseline);
                DrawTrack("作者快照", _draftCandidate);
            }
            foreach (var line in _draftHealthChanges) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedMiniLabel);

            void DrawTrack(string label, Capture track)
            {
                var selected = ReferenceEquals(_preview, track);
                var caption = $"{label} {MobaSkillFlowRevision.Short(track.FlowRevision)}";
                using (new EditorGUI.DisabledScope(selected))
                {
                    if (!GUILayout.Button(new GUIContent(caption, track.FlowRevision), EditorStyles.miniButton)) return;
                    var frame = PlaybackCursor;
                    SetPlaying(false);
                    LoadPlayback(track);
                    Seek(frame);
                }
            }
        }
    }
}

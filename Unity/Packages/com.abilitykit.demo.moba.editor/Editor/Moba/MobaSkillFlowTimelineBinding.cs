using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AbilityKit.ActionEditorImpl;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Game.Battle.Component;
using AbilityKit.HFSM.Definition;
using NBC.ActionEditor;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 创建和校验 ActionEditor 作者时间轴及其配对导出，不写 SkillFlowCO 或发布 Flow。
    /// </summary>
    internal static class MobaSkillFlowTimelineBinding
    {
        internal const string Folder = MobaExplainPublishedContent.Package + "Resources/moba/action_timeline";
        internal const string LogicSuffix = ".moba.logic.json";
        internal const string PresentationSuffix = ".moba.presentation.json";
        internal const int MinimumDurationMs = 100;

        internal static bool IsSourcePath(string path) =>
            path != null && path.StartsWith(Folder + "/", StringComparison.Ordinal) &&
            path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".logic.json", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".presentation.json", StringComparison.OrdinalIgnoreCase) &&
            !path.Contains('\\') && !path.Split('/').Any(part => part is ".." or "." or "");

        internal static string PairedPath(string source, string suffix) => source.Substring(0, source.Length - ".json".Length) + suffix;

        internal static string SourcePathForLogic(string logicPath)
        {
            if (logicPath == null || !logicPath.EndsWith(LogicSuffix, StringComparison.Ordinal)) return null;
            var source = logicPath.Substring(0, logicPath.Length - LogicSuffix.Length) + ".json";
            return IsSourcePath(source) ? source : null;
        }

        internal static bool ContainsHfsmRequest(int effectId, MobaExplainPublishedContent content)
        {
            var actionId = TriggeringConstants.GetActionId(TriggeringConstants.Actions.SetHfsmParameter).Value;
            return effectId > 0 && content.TryGetTriggerPlan(effectId, out var record) &&
                MobaEffectiveTriggerActions.Enumerate(record, $"trigger[{effectId}]").Any(leaf => leaf.Action.Id.Value == actionId);
        }

        internal static string DescribeEffectPoint(int effectId, int atMs, MobaExplainPublishedContent content)
        {
            var rule = effectId > 0 ? content.Find(MobaExplainPublishedContent.Triggers, effectId) : null;
            var name = rule?.Value<string>("Name") ?? rule?.Value<string>("name");
            var kind = ContainsHfsmRequest(effectId, content) ? "HFSM 请求" : "执行效果";
            var subject = string.IsNullOrWhiteSpace(name) ? string.Empty : $" · {name}";
            return $"{atMs} ms · {kind} #{effectId}{subject}";
        }

        internal static IEnumerable<SkillTimelineEventDTO> ReadPoints(SkillTimelinePhaseDTO timeline) =>
            MobaSkillFlowTriggerReferences.ReadTimeline(timeline)
                .Select(field => field.TimelineEvent).OrderBy(point => point.AtMs);

        internal static int EffectTriggerId(SkillTimelineEventDTO point) =>
            point.RequestCastAction || point.EffectId <= 0 ? 0 : point.EffectId;

        internal static string DescribePoint(SkillTimelineEventDTO point, MobaExplainPublishedContent content)
        {
            if (point.RequestCastAction) return $"{point.AtMs} ms · HFSM 请求施法动作";
            return DescribeEffectPoint(point.EffectId, point.AtMs, content);
        }

        internal static SkillTimelineEventDTO[] ReadHfsmRequests(SkillTimelinePhaseDTO timeline, MobaExplainPublishedContent content) =>
            ReadPoints(timeline).Where(point => point.RequestCastAction ||
                EffectTriggerId(point) > 0 && ContainsHfsmRequest(point.EffectId, content)).ToArray();

        internal static bool TryGetSkillSourceId(string path, out int skillId)
        {
            skillId = 0;
            if (!IsSourcePath(path)) return false;
            var name = Path.GetFileNameWithoutExtension(path);
            return name.StartsWith("skill_", StringComparison.Ordinal) &&
                int.TryParse(name.Substring("skill_".Length), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out skillId) && skillId > 0;
        }

        internal static void ValidateSource(string sourceFile)
        {
            var source = JObject.Parse(File.ReadAllText(sourceFile));
            if (source.Value<string>("$type") != typeof(SkillAsset).FullName || source.Value<bool?>("exportMobaRuntime") != true)
                throw new InvalidDataException("请选择已启用 MOBA 双通道导出的 ActionEditor 技能源。");
        }

        internal static (string Source, TextAsset Logic) CreateBoundTimeline(int flowId, SkillTimelinePhaseDTO timeline)
        {
            var path = $"{Folder}/flow_{flowId}_timeline_{Guid.NewGuid():N}.json";
            var absolute = MobaExplainPublishedContent.Absolute(path);
            WriteTimelineSource(absolute, timeline);
            try
            {
                var draft = NBC.ActionEditor.Json.Deserialize(typeof(Asset), File.ReadAllText(absolute)) as Asset
                    ?? throw new InvalidDataException("无法读回生成的 ActionEditor 时间轴。");
                draft.Init();
                LogicJsonExporter.ExportLogicJson(draft, absolute);
                var compiled = ReadExport(absolute);
                if (compiled.DurationMs != timeline.DurationMs || !SamePoints(timeline.Events, compiled.Events))
                    throw new InvalidDataException("ActionEditor 导出无法保留原时长、打点或同刻顺序，未绑定此阶段。");
                var logicPath = PairedPath(path, LogicSuffix);
                foreach (var output in new[] { path, logicPath, PairedPath(path, PresentationSuffix) })
                    AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);
                var logic = AssetDatabase.LoadAssetAtPath<TextAsset>(logicPath)
                    ?? throw new InvalidDataException("无法导入生成的逻辑时间轴。");
                return (path, logic);
            }
            catch
            {
                foreach (var output in new[] { path, PairedPath(path, LogicSuffix), PairedPath(path, PresentationSuffix) })
                {
                    if (AssetDatabase.AssetPathToGUID(output, AssetPathToGUIDOptions.OnlyExistingAssets) != string.Empty)
                        AssetDatabase.DeleteAsset(output);
                    else File.Delete(MobaExplainPublishedContent.Absolute(output));
                }
                throw;
            }
        }

        internal static void WriteTimelineSource(string path, SkillTimelinePhaseDTO timeline)
        {
            var points = timeline?.Events ?? Array.Empty<SkillTimelineEventDTO>();
            if (timeline == null || timeline.DurationMs < MinimumDurationMs || points.Any(point => point == null || (!point.RequestCastAction && point.EffectId <= 0) ||
                    point.ExecuteMode != 0 || point.AtMs < 0 || point.AtMs > timeline.DurationMs) ||
                !points.Select(point => point.AtMs).SequenceEqual(points.Select(point => point.AtMs).OrderBy(time => time)))
                throw new InvalidDataException($"无法等价迁移。ActionEditor 要求时长至少 {MinimumDurationMs} ms，且打点有效、按时间排列并使用内部执行模式。");
            var draft = new SkillAsset { exportMobaRuntime = true, Length = timeline.DurationMs / 1000f };
            draft.RangeMax = draft.ViewTimeMax = Math.Max(draft.Length, 1f);
            var track = new SignalTrack { Name = "逻辑打点" };
            foreach (var point in points)
                track.Clips.Add(point.RequestCastAction
                    ? (Clip)new RequestCastAction { Name = "请求施法动作", StartTime = point.AtMs / 1000f }
                    : new ExecuteEffect { Name = $"效果 #{point.EffectId}", StartTime = point.AtMs / 1000f,
                    effectId = point.EffectId, eventTag = point.EventTag ?? string.Empty, abortOnFailure = point.AbortOnFailure });
            var group = new Group { Name = "阶段逻辑" };
            group.Tracks.Add(track);
            draft.groups.Add(group);
            var json = NBC.ActionEditor.Json.Serialize(draft);
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("无法序列化 ActionEditor 时间轴草稿。");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(json);
        }

        internal static bool SamePoints(SkillTimelineEventDTO[] before, SkillTimelineEventDTO[] after)
        {
            before ??= Array.Empty<SkillTimelineEventDTO>();
            after ??= Array.Empty<SkillTimelineEventDTO>();
            return before.Length == after.Length && before.Zip(after, (original, compiled) => original != null && compiled != null &&
                original.RequestCastAction == compiled.RequestCastAction && original.AtMs == compiled.AtMs && original.EffectId == compiled.EffectId && original.ExecuteMode == compiled.ExecuteMode &&
                original.AbortOnFailure == compiled.AbortOnFailure && (original.EventTag ?? "") == (compiled.EventTag ?? "")).All(match => match);
        }

        internal static SkillTimelinePhaseDTO ReadExport(string sourceFile) => ReadExport(sourceFile, out _, out _);

        internal static SkillTimelinePhaseDTO ReadExport(string sourceFile, out SkillAssetDto visuals, out string presentationJson)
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
            presentationJson = File.ReadAllText(presentation);
            visuals = ActionTimelineJson.LoadForRuntime(presentationJson, ActionTimelineRuntimeTypes.Presentation);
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
            var changed = !SamePoints(oldEvents, newEvents);
            return $"阶段时长：{before?.DurationMs ?? 0} → {after.DurationMs} ms\n" +
                $"逻辑打点：{oldEvents.Length} → {newEvents.Length} 条（{(changed ? "内容有变化" : "内容一致")}）";
        }
    }

    /// <summary>
    /// 从角色和技能的实际绑定解析施法请求，不以时间轴文件名猜测技能归属。
    /// </summary>
    internal static class MobaTimelineCastBindings
    {
        internal sealed class Row
        {
            internal int HeroId;
            internal int SkillId;
            internal string Label;
            internal string Profile;
            internal string Event;
            internal string State;
            internal Playback[] Animations = Array.Empty<Playback>();
            internal string Issue;
        }

        internal sealed class Playback
        {
            internal string AnimatorState;
            internal int ModelId;
            internal string ActionKey;
            internal int Layer;
            internal int FrameCount;
            internal decimal FrameRate;
            internal bool HasCatalogLink => ModelId > 0 && !string.IsNullOrWhiteSpace(ActionKey);
        }

        internal static int[] ReferencingFlows(string source, IEnumerable<SkillFlowDef> flows) => flows
            .Where(flow => flow != null && MobaSkillFlowStructure.Read(flow, 0).SelectMany(stage => stage.Flatten())
                .Any(stage => stage.Phase is SkillTimelinePhaseDef timeline && timeline.MobaLogicTimeline != null &&
                    string.Equals(source, MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(timeline.MobaLogicTimeline)),
                        StringComparison.OrdinalIgnoreCase)))
            .Select(flow => flow.Id).Distinct().ToArray();

        internal static Row[] Read(IEnumerable<int> flowIds, MobaExplainPublishedContent content)
        {
            var ids = flowIds.Where(id => id > 0).ToHashSet();
            var loader = new ResourcesTextAssetLoader();
            var profiles = new MobaCharacterHfsmProfileCatalog(loader);
            var actions = CharacterPresentationActionCatalog.Load(loader);
            return content.Rows(MobaExplainPublishedContent.Skills)
                .Where(skill => ids.Contains(skill.Value<int>("CastFlowId")) || ids.Contains(skill.Value<int>("PreCastFlowId")))
                .OrderBy(skill => skill.Value<int>("Id"))
                .SelectMany(skill => ForSkill(skill)).ToArray();

            IEnumerable<Row> ForSkill(JObject skill)
            {
                var skillId = skill.Value<int>("Id");
                var heroes = content.Rows(MobaExplainPublishedContent.Heroes).Where(hero =>
                    MobaExplainPublishedContent.Ids(hero, "SkillIds").Contains(skillId) ||
                    MobaExplainPublishedContent.Ids(hero, "AdditionalSkillSlots").Contains(skillId) ||
                    content.Find(MobaExplainPublishedContent.Luban + "attribute_templates", hero.Value<int>("AttributeTemplateId"))
                        ?.Value<int>("BasicAttackSkillId") == skillId).OrderBy(hero => hero.Value<int>("Id")).ToArray();
                if (heroes.Length == 0)
                    yield return new Row { SkillId = skillId, Label = $"{skill["Name"]} · #{skillId}", Issue = "发布角色配置中没有找到持有者。" };
                foreach (var hero in heroes)
                {
                    var heroId = hero.Value<int>("Id");
                    var row = new Row { HeroId = heroId, SkillId = skillId, Label = $"{hero["Name"]} · {skill["Name"]} · #{skillId}" };
                    try { Resolve(row, profiles.Resolve(heroId), actions); }
                    catch (Exception error) { row.Issue = "无法解析发布绑定：" + error.Message; }
                    yield return row;
                }
            }
        }

        private static void Resolve(Row row, StateMachineDefinition definition, CharacterPresentationActionCatalog actions)
        {
            row.Profile = definition.DefinitionId == MobaCharacterHfsmProfile.Id ? "character_hfsm_default" : $"character_hfsm_{row.HeroId}";
            var cast = MobaCharacterBindings.For(definition).Cast(row.SkillId);
            if (string.IsNullOrWhiteSpace(cast?.ActionRequestEvent) || string.IsNullOrWhiteSpace(cast.ActionRequestPath))
            {
                row.Issue = "此技能未配置时间轴施法请求绑定；添加打点不会自动选择动作。";
                return;
            }
            row.Event = cast.ActionRequestEvent;
            row.State = cast.ActionRequestPath;
            if (!TryFindState(definition, row.State, out var machine, out var state) ||
                !machine.Transitions.Any(edge => !edge.ExitMachine && edge.TriggerId == row.Event && edge.ToStateId == state.Id))
            {
                row.Issue = "HFSM 图上找不到此事件到达目标状态的转换。";
                return;
            }
            if (actions.CreateForEntityCode(row.HeroId).TryGet(row.State, row.SkillId, out var action))
                row.Animations = ReadPlaybacks(action);
            if (row.Animations.Length == 0) row.Issue = "已发布的动作映射没有可显示的动画。";
        }

        internal static bool TryFindState(StateMachineDefinition definition, string path, out MachineDefinition machine, out StateDefinition state)
        {
            machine = null;
            state = null;
            var parts = path?.Split('/');
            if (parts == null || parts.Length == 0 || (parts.Length & 1) != 0) return false;
            var machineId = definition.RootMachineId;
            for (var index = 0; index < parts.Length; index += 2)
            {
                if (parts[index] != machineId) return false;
                machine = definition.Machines.Find(item => item.Id == machineId);
                state = machine?.States.Find(item => item.Id == parts[index + 1]);
                if (state == null) return false;
                machineId = state.ChildMachineId;
            }
            return true;
        }

        internal static Playback[] ReadPlaybacks(CharacterPresentationAction action) => EnumeratePlays(action)
            .GroupBy(play => (play.ModelId, play.AnimationKey, play.AnimatorState, play.Layer, play.FrameCount, play.FrameRate))
            .Select(group => new Playback
            {
                ModelId = group.Key.ModelId, ActionKey = group.Key.AnimationKey, AnimatorState = group.Key.AnimatorState,
                Layer = group.Key.Layer, FrameCount = group.Key.FrameCount, FrameRate = group.Key.FrameRate,
            }).ToArray();

        private static IEnumerable<CharacterPresentationAction> EnumeratePlays(CharacterPresentationAction action)
        {
            if (action == null) yield break;
            if (action.Type == "play" && !string.IsNullOrWhiteSpace(action.AnimatorState)) yield return action;
            if (action.Actions == null) yield break;
            foreach (var play in action.Actions.SelectMany(EnumeratePlays)) yield return play;
        }
    }

    /// <summary>
    /// 保留时间轴时机编辑，并揭示当前技能解析到的 HFSM 及动画映射。
    /// </summary>
    [CustomInspectors(typeof(RequestCastAction))]
    public sealed class MobaTimelineCastActionInspector : ActionClipInspector<RequestCastAction>
    {
        private readonly MobaExplainPublishedContent _published = new MobaExplainPublishedContent();
        private string _source;
        private string _bindingNote;
        private MobaTimelineCastBindings.Row[] _rows = Array.Empty<MobaTimelineCastBindings.Row>();

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            var atMs = (int)Math.Round((double)action.StartTime * 1000, MidpointRounding.AwayFromZero);
            using (new EditorGUI.DisabledScope(action.IsLocked || App.IsPlay || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUI.BeginChangeCheck();
                var nextMs = EditorGUILayout.DelayedIntField("阶段请求时间 (ms)", atMs);
                if (EditorGUI.EndChangeCheck())
                {
                    action.StartTime = Mathf.Clamp(nextMs / 1000f, action.Parent.StartTime, action.Parent.EndTime);
                    App.Repaint();
                }
            }
            EditorGUILayout.HelpBox("到点按角色的技能绑定请求 HFSM 转换。只有当帧进入才执行后续效果；不强制播放、不排队。", MessageType.Info);
            var source = AssetDatabase.GetAssetPath(App.TextAsset);
            if (!MobaSkillFlowTimelineBinding.IsSourcePath(source)) return;
            var refresh = GUILayout.Button("刷新绑定检视");
            if (source != _source || refresh) ReloadBindings(source);
            EditorGUILayout.LabelField("引用技能与动作", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("来自当前 Flow 引用和已发布的 HFSM／表现配置", EditorStyles.wordWrappedMiniLabel);
            if (_bindingNote != null) EditorGUILayout.HelpBox(_bindingNote, MessageType.Info);
            foreach (var row in _rows)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(row.Label, EditorStyles.wordWrappedLabel);
                    if (row.Event != null) EditorGUILayout.SelectableLabel(row.Event, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                    if (row.State != null) EditorGUILayout.LabelField("目标：" + row.State, EditorStyles.wordWrappedMiniLabel);
                    foreach (var animation in row.Animations)
                        DrawPlayback(animation);
                    if (row.Issue != null) EditorGUILayout.HelpBox(row.Issue, MessageType.Warning);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (row.Profile != null && GUILayout.Button("打开 HFSM"))
                            MobaStateMachineAuthoringWindow.OpenCharacterState(row.Profile, row.State);
                        if (row.State != null && row.Animations.Any(animation => !animation.HasCatalogLink) &&
                            GUILayout.Button("查看已发布内联映射"))
                        {
                            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(
                                MobaExplainPublishedContent.PublishedPath(CharacterPresentationActionCatalog.ResourcePath));
                            if (asset != null) AssetDatabase.OpenAsset(asset);
                            else EditorUtility.DisplayDialog("动作映射", "未找到发布的角色动作映射。", "关闭");
                        }
                    }
                }
            }
        }

        private static void DrawPlayback(MobaTimelineCastBindings.Playback animation)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Animator：" + animation.AnimatorState, EditorStyles.wordWrappedLabel);
                if (animation.FrameCount > 0 && animation.FrameRate > 0)
                    EditorGUILayout.LabelField($"素材：{animation.FrameCount} 帧 / {animation.FrameRate:G} FPS · Layer {animation.Layer}（非阶段时长）",
                        EditorStyles.wordWrappedMiniLabel);
                if (!animation.HasCatalogLink)
                {
                    EditorGUILayout.LabelField("旧内联映射 · 无独立动作键", EditorStyles.miniLabel);
                    return;
                }
                EditorGUILayout.LabelField($"动作目录：模型 {animation.ModelId} / {animation.ActionKey}", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button(new GUIContent("预览 / 编辑这个动作", "按模型与动作键定位素材；不修改时间轴或施法时机。")))
                    MobaCharacterAnimationSyncWindow.OpenForModel(animation.ModelId, animation.ActionKey);
            }
        }

        private void ReloadBindings(string source)
        {
            _source = source;
            _rows = Array.Empty<MobaTimelineCastBindings.Row>();
            _bindingNote = null;
            try
            {
                var flows = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset)?.dataList;
                var references = MobaTimelineCastBindings.ReferencingFlows(source, flows ?? Array.Empty<SkillFlowDef>());
                if (references.Length == 0)
                {
                    _bindingNote = "当前 SkillFlowCO 尚未有阶段引用这条时间轴，无法确定会请求哪个动作。";
                    return;
                }
                _published.Refresh();
                _rows = MobaTimelineCastBindings.Read(references, _published);
                if (_rows.Length == 0) _bindingNote = "发布的技能表没有绑定这些 Flow：" + string.Join("、", references);
            }
            catch (Exception error) { _bindingNote = "读取动作绑定失败：" + error.Message; }
        }
    }

    [CustomInspectors(typeof(ExecuteEffect))]
    public sealed class MobaTimelineEffectInspector : ActionClipInspector<ExecuteEffect>
    {
        private readonly MobaExplainPublishedContent _published = new MobaExplainPublishedContent();

        /// <summary>
        /// 保留通用片段字段；对已发布 HFSM 请求提供规则与实演入口。
        /// </summary>
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            var path = AssetDatabase.GetAssetPath(App.TextAsset);
            if (!MobaSkillFlowTimelineBinding.IsSourcePath(path) || action.effectId <= 0) return;
            _published.Refresh();
            var atMs = (int)Math.Round((double)action.StartTime * 1000, MidpointRounding.AwayFromZero);
            using (new EditorGUI.DisabledScope(action.IsLocked || App.IsPlay || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUI.BeginChangeCheck();
                var nextMs = EditorGUILayout.DelayedIntField("阶段触发时间 (ms)", atMs);
                if (EditorGUI.EndChangeCheck())
                {
                    action.StartTime = Mathf.Clamp(nextMs / 1000f, action.Parent.StartTime, action.Parent.EndTime);
                    atMs = (int)Math.Round((double)action.StartTime * 1000, MidpointRounding.AwayFromZero);
                    App.Repaint();
                }
            }
            var isRequest = MobaSkillFlowTimelineBinding.ContainsHfsmRequest(action.effectId, _published);
            var explanation = isRequest
                ? "到点执行规则，其中包含 HFSM 参数写入动作；实际执行及切换由规则与状态机判断。"
                : "到点调用 Trigger，不等于命中或伤害结算时刻。";
            var timing = MobaSkillFlowTimelineBinding.DescribeEffectPoint(action.effectId, atMs, _published);
            EditorGUILayout.HelpBox($"{timing}\n{explanation}\n拖动逻辑打点或输入毫秒；拖动预览不会执行战斗逻辑。", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(isRequest ? "编辑请求规则" : "编辑效果规则")) MobaExplainWorkbenchTools.EditTrigger(action.effectId);
                if (isRequest && MobaSkillFlowTimelineBinding.TryGetSkillSourceId(path, out var skillId) &&
                    _published.Find(MobaExplainPublishedContent.Skills, skillId) is { } skill &&
                    GUILayout.Button(new GUIContent("查看 HFSM 实演", "重新运行已发布技能预览并打开 HFSM 请求与状态证据；不读取当前 ActionEditor 草稿。只有实际状态或动作证据才代表切换结果。")))
                    MobaSkillPreviewWindow.OpenSkill(skillId, passive: false, title: $"#{skillId} {skill["Name"]}", refresh: true,
                        showHfsmEvidence: true, focusTriggerId: action.effectId);
            }
        }
    }
}

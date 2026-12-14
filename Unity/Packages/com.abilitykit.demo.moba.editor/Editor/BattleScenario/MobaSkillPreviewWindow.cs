#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Game.Editor;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Scenario;
using UnityEditor;
using UnityEngine;
using PredictionInput = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.PredictionInput;
using RollbackPhase = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.RollbackPhase;
using RollbackStep = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.RollbackStep;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 在 Edit Mode 内实演已保存的本地战斗用例，并可独立运行原有场景断言。
    /// </summary>
    internal sealed partial class MobaSkillPreviewWindow : EditorWindow
    {
        private const int TimelineLimit = 8;
        private const string CompareHealthTag = "frame-rollback-compare-health";
        private const string CompareProjectileLifecycleTag = "frame-rollback-compare-projectile-lifecycle";
        private const string CompareActionsTag = "frame-rollback-compare-actions";
        private readonly List<BattleScenarioCaseEntry> _entries = new();
        private readonly ScenarioPreviewCache<MobaBattleScenarioCapture.Result> _cache = new(TimelineLimit);
        private readonly ScenarioPreviewCache<MobaBattleScenarioCapture.Result> _rollbackCache = new(TimelineLimit);
        private readonly Dictionary<PredictionInput, ScenarioPreviewCache<MobaBattleScenarioCapture.Result>> _localCaches = new();
        private readonly Dictionary<string, MobaSkillPreviewCoverage.Status> _coverage = new(StringComparer.Ordinal);
        [SerializeField] private string _selection = "";
        [SerializeField] private string _query = "";
        [SerializeField] private string _groupDirectory = "";
        [SerializeField] private string _tag = "";
        [SerializeField] private bool _frameRollback;
        [SerializeField] private PredictionInput _predictionInput;
        [SerializeField] private int _focusedSkillId;
        [SerializeField] private bool _focusedPassive;
        [SerializeField] private string _focusedSkillTitle;
        private BattleScenarioCaseEntry[] _focusedCases = Array.Empty<BattleScenarioCaseEntry>();
        private bool _importBeforeRefresh;
        private bool _focusedResourcesDirty;
        private bool _autoplayFocusedCapture;
        private Action _returnToExplanation;
        private Vector2 _scroll;
        private string _pending;
        private bool _pendingAutoplay;
        private string _error;
        private string _coverageError;
        private string _showcaseError;
        private MobaHeroShowcaseCatalog.Hero[] _showcases = Array.Empty<MobaHeroShowcaseCatalog.Hero>();
        private MobaHeroShowcaseCatalog.Hero _showcase;
        private int _showcaseChapter;
        private bool _refresh;
        private bool _playing;
        private readonly PreviewPlaybackClock _clock = new();
        private MobaBattleScenarioCapture.Result _preview;
        private (int ActorId, int ProjectileId, int? PredictedExit, int? ReplayedExit, int? AuthorityExit)[] _projectileComparison;
        private BattlePreviewStage _stage;
        private BattlePreviewStage _authorityStage;
        private Bounds _comparisonFraming;
        private bool _sameFrame;
        private bool _quickCorrection;
        private IReadOnlyList<RollbackStep> _playbackSteps;
        private int _rollbackCursor;
        private bool _usingPredictionTrack;

        internal sealed class FocusedObservation
        {
            internal readonly MobaSkillPreviewWindow Window;
            internal readonly int SkillId;
            internal readonly bool Passive;
            internal readonly BattleScenarioCaseEntry Case;
            internal readonly MobaBattleScenarioCapture.Result Capture;
            internal CaseAcceptance Acceptance { get; } = new();

            internal FocusedObservation(MobaSkillPreviewWindow window, BattleScenarioCaseEntry entry)
            {
                Window = window;
                SkillId = window._focusedSkillId;
                Passive = window._focusedPassive;
                Case = entry;
                Capture = window._preview;
            }

            internal bool OpenFrame(int frame, Action returnToExplanation = null)
            {
                if (CurrentObservation != this || Window == null ||
                    EditorApplication.isPlayingOrWillChangePlaymode || frame < 0 || frame >= Capture.Timeline.Frames.Count) return false;
                Window.SetPlaying(false);
                if (returnToExplanation != null) Window._returnToExplanation = returnToExplanation;
                Window.Seek(frame);
                Window.Show();
                Window.Focus();
                Window.Repaint();
                return true;
            }
        }

        internal static FocusedObservation CurrentObservation { get; private set; }
        internal static event Action ObservationChanged;

        private void ClearObservation()
        {
            if (CurrentObservation?.Window != this) return;
            CurrentObservation = null;
            ObservationChanged?.Invoke();
        }

        [MenuItem(MobaDemoSceneMenu.MenuRoot + "技能预览窗口", priority = 16)]
        private static void Open() => OpenCase(null);

        internal static void OpenCase(string path) => OpenCase(path, frameRollback: false);

        internal static void OpenRollbackCase(string path) => OpenCase(path, frameRollback: true);

        /// <summary>
        /// 在可停靠的技能预览窗口中集中显示指定技能，不打开战斗场景或进入 Play Mode。
        /// </summary>
        internal static void OpenSkill(int skillId, bool passive, string title, bool refresh = false, string casePath = null,
            bool showHfsmEvidence = false, int focusTriggerId = 0, EvidenceRerun evidenceRerun = null, Action returnToExplanation = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("战斗预览", "请退出播放模式后再打开技能预览。", "关闭");
                return;
            }
            var window = GetWindow<MobaSkillPreviewWindow>();
            window.FocusSkill(skillId, passive, title);
            window._returnToExplanation = returnToExplanation;
            window._evidenceFocusTriggerId = showHfsmEvidence ? focusTriggerId : 0;
            if (evidenceRerun != null) window.RequestPublishedEvidenceRerun(evidenceRerun);
            else
            {
                if (refresh || window._flowDraft != null) window.RequestFocusedRefresh();
                if (casePath != null) window.OpenFocusedCase(casePath);
            }
            if (showHfsmEvidence)
            {
                window._showExecutionEvidence = true;
                window._evidenceCategory = (int)MobaSkillPreviewEvidence.Kind.Hfsm + 1;
                window._selectedEvidenceDetail = null;
            }
            window.Show();
        }

        private static void OpenCase(string path, bool frameRollback)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var window = GetWindow<MobaSkillPreviewWindow>();
            window.ShowLibrary();
            window.Show();
            if (!string.IsNullOrEmpty(path)) window.Select(path, frameRollback);
        }

        private void OnEnable()
        {
            UpdateWindowMode();
            EditorApplication.update += UpdatePreview;
            EditorApplication.projectChanged += OnProjectChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Release;
            MarkRefresh();
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdatePreview;
            EditorApplication.projectChanged -= OnProjectChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Release;
            Release();
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) Release();
            if (state == PlayModeStateChange.EnteredEditMode) MarkRefresh();
        }

        private void Release()
        {
            ClearObservation();
            ResetEvidenceRerun();
            _executionEvidence = default;
            _flowDraft = null;
            ClearDraftResults();
            _playing = false;
            _preview = null;
            _playbackSteps = null;
            _projectileComparison = null;
            _cache.Clear();
            _rollbackCache.Clear();
            _localCaches.Clear();
            _stage?.Dispose();
            _stage = null;
            _authorityStage?.Dispose();
            _authorityStage = null;
        }

        private void MarkRefresh()
        {
            ClearObservation();
            _refresh = true;
        }

        private void OnProjectChanged()
        {
            if (_focusedSkillId == 0) MarkRefresh();
            else
            {
                _focusedResourcesDirty = true;
                ClearObservation();
            }
        }

        private void UpdateWindowMode()
        {
            titleContent = new GUIContent(_focusedSkillId > 0 ? "战斗预览" : "技能预览");
            minSize = _focusedSkillId > 0 ? new Vector2(320, 245) : new Vector2(650, 370);
        }

        private void ShowLibrary()
        {
            if (_flowDraft != null) RequestFocusedRefresh();
            ClearObservation();
            _requestedCasePath = null;
            _focusedSkillId = 0;
            ResetEvidenceRerun();
            _focusedCases = Array.Empty<BattleScenarioCaseEntry>();
            UpdateWindowMode();
            Repaint();
        }

        /// <summary>
        /// 切换说明技能时重新选择对应场景；打开同一技能不会重置播放位置。
        /// </summary>
        internal void FocusSkill(int skillId, bool passive, string title)
        {
            _focusedSkillTitle = title;
            if (_focusedSkillId == skillId && _focusedPassive == passive) return;
            _returnToExplanation = null;
            ResetEvidenceRerun();
            _flowDraft = null;
            ClearDraftResults();
            _focusedSkillId = skillId;
            _focusedPassive = passive;
            _focusedCases = Array.Empty<BattleScenarioCaseEntry>();
            _requestedCasePath = null;
            _showcase = null;
            _selection = "";
            _pending = null;
            _preview = null;
            _playing = false;
            _autoplayFocusedCapture = true;
            _error = null;
            UpdateWindowMode();
            MarkRefresh();
            Repaint();
        }

        /// <summary>
        /// 仅在当前窗口会话中筛选待处理用例，不把排查视图保存为预览默认视图。
        /// </summary>
        internal bool OnlyPending { get; set; }

        /// <summary>
        /// 当前选择的章节或单项预设路径。
        /// </summary>
        internal string SelectedPreviewPath => _selection;

        internal IReadOnlyList<BattleScenarioCaseEntry> FocusedCases => _focusedCases;

        /// <summary>
        /// 在下一次编辑器更新同步导入磁盘资源并重新采样，保留仍可用的同一用例。
        /// </summary>
        internal void RequestFocusedRefresh(bool importBeforeRefresh = true)
        {
            ResetEvidenceRerun();
            if (_flowDraft != null) _preview = null;
            _flowDraft = null;
            ClearDraftResults();
            _importBeforeRefresh = importBeforeRefresh;
            _autoplayFocusedCapture = false;
            _playing = false;
            MarkRefresh();
        }

        /// <summary>
        /// 重新读取用例和覆盖元数据，不因覆盖状态变化而丢失当前预览。
        /// </summary>
        internal void RefreshLibrary()
        {
            ClearObservation();
            _refresh = false;
            if (_importBeforeRefresh)
            {
                _importBeforeRefresh = false;
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            var replay = _preview != null && File.Exists(_selection);
            var resumeShowcase = _pending != null ? _pendingAutoplay : _playing;
            _entries.Clear();
            _cache.Clear();
            _rollbackCache.Clear();
            _localCaches.Clear();
            _coverage.Clear();
            var directory = MobaBattleScenarioRunner.DefaultArchivePresetDirectory();
            _entries.AddRange(BattleScenarioCaseEntry.ReadDirectory(directory));
            _showcases = MobaHeroShowcaseCatalog.Load(directory, _entries, out _showcaseError);
            var showcaseId = _showcase?.Id;
            _showcase = _showcases.FirstOrDefault(hero => hero.Id == showcaseId);
            var index = MobaSkillPreviewCoverage.Load(directory, out _coverageError);
            foreach (var entry in _entries) _coverage[entry.Path] = index.Evaluate(entry.Path, entry.CaseId);
            _stage?.RefreshResources();
            _authorityStage?.RefreshResources();
            _focusedResourcesDirty = false;
            _preview = null;
            _error = null;
            if (_focusedSkillId > 0)
            {
                var previewIndex = new MobaSkillPreviewIndex();
                previewIndex.Rebuild(directory, _entries);
                _focusedCases = previewIndex.Find(_focusedSkillId, _focusedPassive);
                var requested = _requestedCasePath;
                _requestedCasePath = null;
                var chosen = requested != null ? _focusedCases.FirstOrDefault(entry => entry.Path == requested)
                    : _focusedCases.FirstOrDefault(entry => entry.Path == _selection) ?? _focusedCases.FirstOrDefault();
                if (_pendingEvidenceRerun != null && (chosen == null || !_pendingEvidenceRerun.MatchesCase(chosen.Path, chosen.CaseId)) ||
                    _timelineTrial != null && chosen?.CaseId != _timelineTrial.Case.CaseId) chosen = null;
                if (chosen != null) QueuePreview(chosen.Path, false, PredictionInput.LateRemote, _autoplayFocusedCapture);
                else
                {
                    _selection = "";
                    _pending = null;
                    _playing = false;
                    if (requested != null) _error = "所选用例已不存在或不再匹配此技能，请重新选择。";
                    ResetEvidenceRerun();
                }
                _autoplayFocusedCapture = false;
                return;
            }
            var initial = _pending ?? (replay ? _selection : null);
            if (_showcase != null) SelectShowcaseChapter(_showcaseChapter, resumeShowcase);
            else if (initial != null) Select(initial, _frameRollback, _predictionInput);
            else _playing = false;
        }

        private bool CanSkip(string path) => _coverage.TryGetValue(path, out var status) && status.CanSkip;

        /// <summary>
        /// 返回当前分组、搜索及验收筛选后的可点选用例。
        /// </summary>
        internal BattleScenarioCaseEntry[] GetVisibleEntries()
        {
            var matches = BattleScenarioCaseEntry.Filter(_entries, _query, _groupDirectory, _tag);
            return (OnlyPending ? matches.Where(entry => !CanSkip(entry.Path)) : matches).ToArray();
        }

        internal BattleScenarioCaseEntry[] GetRollbackExamples() => _entries
            .Where(entry => entry.Tags.Contains(MobaBattleScenarioCapture.FrameRollbackTag))
            .OrderBy(entry => entry.Label, StringComparer.Ordinal).ToArray();

        internal void Select(string path, bool frameRollback = false, PredictionInput input = PredictionInput.LateRemote)
        {
            _showcase = null;
            QueuePreview(path, frameRollback, input, !frameRollback);
        }

        private void QueuePreview(string path, bool frameRollback, PredictionInput input, bool autoplay)
        {
            ClearObservation();
            ClearDraftResults();
            if (_pendingEvidenceRerun?.Path != path || _flowDraft != null || frameRollback) ResetEvidenceRerun();
            _frameRollback = frameRollback;
            _predictionInput = input;
            _selection = Path.GetFullPath(path);
            _pending = _selection;
            _pendingAutoplay = autoplay;
            _playing = false;
            _error = null;
            Repaint();
        }

        /// <summary>
        /// 开始展示指定英雄，每次只生成当前章节的独立预览。
        /// </summary>
        internal void StartShowcase(string heroId)
        {
            _showcase = _showcases.Single(hero => hero.Id == heroId);
            SelectShowcaseChapter(0);
        }

        /// <summary>
        /// 切换当前英雄的代表章节，保留既有单场景加载入口。
        /// </summary>
        internal void SelectShowcaseChapter(int chapter, bool autoplay = true)
        {
            _showcaseChapter = chapter;
            QueuePreview(_showcase.Chapters[chapter].Main.Path, false, PredictionInput.LateRemote, autoplay);
        }

        /// <summary>
        /// 加载排队的当前预览；后续章节不会在此处提前采样。
        /// </summary>
        internal bool LoadPendingPreview()
        {
            if (_pending == null) return false;
            var path = _pending;
            _pending = null;
            _preview = null;
            if (_focusedResourcesDirty)
            {
                _cache.Clear();
                _stage?.RefreshResources();
                _focusedResourcesDirty = false;
            }
            if (_flowDraft != null)
            {
                LoadDraftComparison(path);
                SetPlaying(false);
                return true;
            }
            LoadPlayback(GetPreview(path, _frameRollback, _predictionInput));
            SetPlaying(_pendingAutoplay && _preview.Rollback == null);
            var entry = _focusedSkillId > 0 && !_frameRollback
                ? _focusedCases.FirstOrDefault(candidate => candidate.Path == path) : null;
            CompleteEvidenceRerun(entry);
            if (entry != null)
            {
                CurrentObservation = new FocusedObservation(this, entry);
                ObservationChanged?.Invoke();
            }
            return true;
        }

        /// <summary>
        /// 获取已保存用例的表现预览；用例或关联场景变化时重新采样。
        /// </summary>
        internal MobaBattleScenarioCapture.Result GetPreview(string path, bool frameRollback = false,
            PredictionInput input = PredictionInput.LateRemote)
        {
            var cache = frameRollback ? _rollbackCache : _cache;
            if (frameRollback && input != PredictionInput.LateRemote && !_localCaches.TryGetValue(input, out cache))
                _localCaches.Add(input, cache = new ScenarioPreviewCache<MobaBattleScenarioCapture.Result>(2));
            return cache.GetOrCreate(path, (document, scenario) => CapturePreview(document, scenario, frameRollback, input));
        }

        private MobaBattleScenarioCapture.Result CapturePreview(BattleScenarioDocument document, TestScenario scenario, bool frameRollback,
            PredictionInput input)
        {
            if (frameRollback && !GetPredictionInputs(document.Tags).Contains(input))
                throw new NotSupportedException("当前用例未声明该帧同步预览模式。");
            _stage ??= new BattlePreviewStage();
            var preview = frameRollback
                ? MobaBattleScenarioCapture.CaptureFrameRollback(scenario, _stage.Configs,
                    document.Tags.Contains(MobaBattleScenarioCapture.LiveCheckpointTag), input,
                    document.Tags.Contains(MobaBattleScenarioCapture.OverlapLocalInputTag),
                    captureCharges: document.Tags.Contains(MobaBattleScenarioCapture.CompareChargesTag),
                    useLastInput: document.Tags.Contains(MobaBattleScenarioCapture.LastInputTag),
                    useExtendedDelay: document.Tags.Contains(MobaBattleScenarioCapture.ExtendedDelayTag))
                : MobaBattleScenarioCapture.Capture(scenario, _stage.Configs, _focusedPassive ? 0 : _focusedSkillId);
            _stage.Warm(preview.Timeline);
            if (preview.Rollback != null) _stage.Warm(preview.Rollback.Prediction);
            return preview;
        }

        private void UpdatePreview()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            try
            {
                UpdateCaseAcceptance();
                if (_refresh)
                {
                    _refresh = false;
                    RefreshLibrary();
                    Repaint();
                }
                if (LoadPendingPreview()) Repaint();
                var timeline = _preview?.Timeline;
                if (_playing && timeline != null)
                {
                    var frames = _clock.Advance(EditorApplication.timeSinceStartup, timeline.TickRate);
                    if (frames > 0) AdvancePlayback(frames);
                    if ((_preview.Rollback == null && _pending == null && _stage.InterpolateProjectileFlights(_clock.FrameFraction)) || frames > 0) Repaint();
                }
            }
            catch (Exception error)
            {
                ClearObservation();
                ResetEvidenceRerun();
                ClearDraftResults();
                _playing = false;
                _preview = null;
                _stage?.Reset();
                _authorityStage?.Reset();
                _error = error.Message;
                Repaint();
            }
        }

        /// <summary>
        /// 推进当前章节；自动播放抵达末帧后才排队下一章，手动拖动不触发切章。
        /// </summary>
        internal void AdvancePlayback(int frames)
        {
            if (!_playing || _preview == null || frames <= 0) return;
            var previous = PlaybackCursor;
            var next = previous + Math.Min(frames, PlaybackEnd - previous);
            if (_preview.Rollback != null)
                for (var index = previous + 1; index <= next; index++)
                    if (_playbackSteps[index].Phase is RollbackPhase.AuthorityMatch or RollbackPhase.LateAuthority or RollbackPhase.Restore or RollbackPhase.CaughtUp)
                    {
                        next = index;
                        SetPlaying(false);
                        break;
                    }
            Seek(next);
            if (PlaybackCursor < PlaybackEnd) return;
            _playing = false;
            if (_showcase != null && _showcaseChapter + 1 < _showcase.Chapters.Count)
                SelectShowcaseChapter(_showcaseChapter + 1);
        }

        private void SetPlaying(bool playing)
        {
            _playing = playing;
            _clock.Reset(EditorApplication.timeSinceStartup);
        }

        /// <summary>
        /// 当前预览帧或回滚比较步骤。
        /// </summary>
        internal int PlaybackCursor => _preview.Rollback == null ? _stage.Frame : _rollbackCursor;
        private int PlaybackEnd => (_playbackSteps?.Count ?? _preview.Timeline.Frames.Count) - 1;

        internal void LoadPlayback(MobaBattleScenarioCapture.Result preview)
        {
            ClearObservation();
            _preview = preview;
            _projectileComparison = null;
            _rollbackCursor = 0;
            _usingPredictionTrack = false;
            _sameFrame = false;
            _stage ??= new BattlePreviewStage();
            var rollback = preview.Rollback;
            _playbackSteps = BuildPlaybackSteps(rollback);
            if (rollback == null)
            {
                _stage.Load(preview.Timeline);
                _authorityStage?.Reset();
                return;
            }
            _authorityStage ??= new BattlePreviewStage(grayActors: true);
            _authorityStage.Warm(rollback.Authority);
            _comparisonFraming = _stage.MeasureFraming(true, preview.Timeline, rollback.Prediction, rollback.Authority);
            _stage.Load(preview.Timeline, _comparisonFraming);
            _authorityStage.Load(rollback.Authority, _comparisonFraming);
        }

        internal (int Client, int Authority) ComparisonFrames => (_stage.Frame, _authorityStage.Frame);
        internal IReadOnlyList<RollbackStep> ComparisonSteps => _playbackSteps;

        private IReadOnlyList<RollbackStep> BuildPlaybackSteps(MobaBattleScenarioCapture.RollbackPreview rollback) =>
            _quickCorrection ? rollback?.Steps.Where(step => !IsIntermediateCorrection(step.Phase)).ToArray() : rollback?.Steps;

        private static bool IsIntermediateCorrection(RollbackPhase phase) =>
            phase is RollbackPhase.LateAuthority or RollbackPhase.Restore or RollbackPhase.Replay;

        internal void SetQuickCorrection(bool enabled)
        {
            if (_quickCorrection == enabled) return;
            _quickCorrection = enabled;
            if (_preview?.Rollback == null) return;

            var previous = _playbackSteps[_rollbackCursor];
            _playbackSteps = BuildPlaybackSteps(_preview.Rollback);
            for (var index = 0; index < _playbackSteps.Count; index++)
            {
                var step = _playbackSteps[index];
                if (enabled && IsIntermediateCorrection(previous.Phase)
                    ? step.Phase != RollbackPhase.CaughtUp
                    : step.Phase != previous.Phase || step.LogicFrame != previous.LogicFrame) continue;
                SetPlaying(false);
                Seek(index);
                return;
            }
        }

        private (BattlePresentationFrame Client, BattlePresentationFrame Authority) ComparisonSamples
        {
            get
            {
                var (client, authority) = ComparisonFrames;
                var track = _usingPredictionTrack ? _preview.Rollback.Prediction : _preview.Timeline;
                return (track.Frames[client], _preview.Rollback.Authority.Frames[authority]);
            }
        }

        internal IEnumerable<(BattlePresentationFrame.ChargeSample Client, BattlePresentationFrame.ChargeSample Authority)> GetComparisonCharges()
        {
            var (client, authority) = ComparisonSamples;
            return client.Charges.Join(authority.Charges, sample => (sample.ActorId, sample.Slot),
                sample => (sample.ActorId, sample.Slot), (predicted, settled) => (predicted, settled));
        }

        internal IEnumerable<(int ActorId, float Client, float Authority)> GetComparisonHealth()
        {
            var rollback = _preview.Rollback;
            var (clientFrame, authorityFrame) = ComparisonFrames;
            var clientTrack = _usingPredictionTrack ? rollback.Prediction : _preview.Timeline;
            return BattleActors(clientTrack.Frames[clientFrame]).Join(BattleActors(rollback.Authority.Frames[authorityFrame]),
                    actor => actor.Projection.ActorId, actor => actor.Projection.ActorId,
                    (client, authority) => (ActorId: client.Projection.ActorId, Client: client.Projection.Hp, Authority: authority.Projection.Hp))
                .OrderBy(row => row.ActorId);

            static IEnumerable<BattlePresentationFrame.ActorSample> BattleActors(BattlePresentationFrame frame) =>
                frame.Actors.Where(actor => actor.Projection.Kind != (int)SpawnEntityKind.Projectile);
        }

        /// <summary>
        /// 对照检查点已有的弹体；Actor 存在性来自当前投影，退出帧来自当前轨已播放的事件。
        /// </summary>
        internal IEnumerable<(int ActorId, int ProjectileId, (bool ActorProjected, int? ExitFrame) Client,
            (bool ActorProjected, int? ExitFrame) Authority)> GetComparisonProjectileLifecycle()
        {
            var rollback = _preview.Rollback;
            var (clientFrame, authorityFrame) = ComparisonFrames;
            var clientTrack = _usingPredictionTrack ? rollback.Prediction : _preview.Timeline;
            _projectileComparison ??= BuildProjectileComparison();
            return _projectileComparison.Select(entry => (entry.ActorId, entry.ProjectileId,
                Read(clientTrack, clientFrame, entry.ActorId, _usingPredictionTrack ? entry.PredictedExit : entry.ReplayedExit),
                Read(rollback.Authority, authorityFrame, entry.ActorId, entry.AuthorityExit)));

            (int, int, int?, int?, int?)[] BuildProjectileComparison()
            {
                if (rollback.CheckpointFrame < 0) return Array.Empty<(int, int, int?, int?, int?)>();
                var checkpoint = rollback.CheckpointFrame;
                return _preview.Timeline.Frames.Take(checkpoint + 1).SelectMany(frame => frame.Projectiles)
                    .Where(entry => entry.Kind == (int)ProjectileEventKind.Spawn && entry.ProjectileActorId > 0 && entry.ProjectileId > 0 &&
                        HasActor(_preview.Timeline.Frames[checkpoint], entry.ProjectileActorId) &&
                        HasActor(rollback.Authority.Frames[checkpoint], entry.ProjectileActorId))
                    .Select(entry => (entry.ProjectileActorId, entry.ProjectileId,
                        FindExit(rollback.Prediction, entry.ProjectileId), FindExit(_preview.Timeline, entry.ProjectileId),
                        FindExit(rollback.Authority, entry.ProjectileId)))
                    .OrderBy(entry => entry.ProjectileActorId).ToArray();
            }

            static int? FindExit(PreviewTimeline<BattlePresentationFrame> track, int projectileId)
            {
                for (var frame = 0; frame < track.Frames.Count; frame++)
                    if (track.Frames[frame].Projectiles.Any(entry => entry.ProjectileId == projectileId &&
                        entry.Kind == (int)ProjectileEventKind.Exit)) return frame;
                return null;
            }

            static (bool ActorProjected, int? ExitFrame) Read(PreviewTimeline<BattlePresentationFrame> track,
                int frame, int actorId, int? exitFrame) =>
                (HasActor(track.Frames[frame], actorId), exitFrame <= frame ? exitFrame : null);

            static bool HasActor(BattlePresentationFrame frame, int actorId) => frame.Actors.Any(actor =>
                actor.Projection.Kind == (int)SpawnEntityKind.Projectile && actor.Projection.ActorId == actorId);
        }

        internal void SetSameFrame(bool sameFrame)
        {
            _sameFrame = sameFrame;
            SetPlaying(false);
            Seek(_rollbackCursor);
        }

        internal void Seek(int cursor)
        {
            var rollback = _preview.Rollback;
            if (rollback == null)
            {
                _stage.Advance(cursor);
                return;
            }
            _rollbackCursor = Mathf.Clamp(cursor, 0, PlaybackEnd);
            var step = _playbackSteps[_rollbackCursor];
            var usePrediction = step.UsesPredictionTrack && rollback.Input != PredictionInput.Match;
            if (usePrediction != _usingPredictionTrack)
            {
                _usingPredictionTrack = usePrediction;
                _stage.Load(_usingPredictionTrack ? rollback.Prediction : _preview.Timeline, _comparisonFraming);
            }
            _stage.Advance(step.LogicFrame);
            _authorityStage.Advance(step.AuthorityViewFrame(_sameFrame));
        }

        private void OnGUI()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("技能预览窗口仅在编辑模式运行。", MessageType.Info);
                return;
            }
            HandlePlaybackShortcut();
            if (_focusedSkillId > 0)
            {
                DrawFocusedPreview();
                return;
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("MOBA / 技能预览", EditorStyles.miniBoldLabel);
                if (GUILayout.Button("英雄展示 ▾", EditorStyles.toolbarDropDown)) DrawShowcaseMenu();
                if (GUILayout.Button("帧同步回滚示例 ▾", EditorStyles.toolbarDropDown)) DrawRollbackExamples();
                GUILayout.FlexibleSpace();
                GUILayout.Label($"编辑模式 · 已缓存 {_cache.Count} / {_entries.Count}", EditorStyles.miniLabel);
                if (GUILayout.Button("刷新资源与用例", EditorStyles.toolbarButton)) MarkRefresh();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Clamp(position.width * 0.29f, 210f, 330f))))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var search = BattleScenarioCaseLibraryView.DrawSearch(_query);
                        if (search != _query) _scroll = Vector2.zero;
                        _query = search;
                    }
                    if (BattleScenarioCaseLibraryView.DrawFilters(_entries, ref _groupDirectory, ref _tag))
                        _scroll = Vector2.zero;
                    var onlyPending = EditorGUILayout.ToggleLeft(new GUIContent("只看待处理",
                        "临时筛选待处理用例；取消勾选即可选择已验收用例。"), OnlyPending);
                    if (onlyPending != OnlyPending) _scroll = Vector2.zero;
                    OnlyPending = onlyPending;
                    if (_coverageError != null) EditorGUILayout.HelpBox(_coverageError, MessageType.Warning);
                    var visible = GetVisibleEntries();
                    EditorGUILayout.LabelField($"显示 {visible.Length} / {_entries.Count} 项", EditorStyles.miniLabel);
                    _scroll = EditorGUILayout.BeginScrollView(_scroll);
                    try
                    {
                        BattleScenarioCaseLibraryView.DrawEntries(visible, entry =>
                        {
                            var cached = _cache.Contains(entry.Path) || _rollbackCache.Contains(entry.Path) ||
                                         _localCaches.Values.Any(cache => cache.Contains(entry.Path));
                            var label = cached ? "● " + entry.Label : entry.Label;
                            var status = _coverage[entry.Path];
                            if (BattleScenarioCaseLibraryView.DrawRow(label, $"{status.Label} · {entry.Metadata}",
                                    $"{entry.Tooltip}\n{status.Details}", _selection == entry.Path))
                                Select(entry.Path);
                        });
                    }
                    finally { EditorGUILayout.EndScrollView(); }
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    if (_showcaseError != null) EditorGUILayout.HelpBox("英雄展示：" + _showcaseError, MessageType.Warning);
                    if (_showcase != null) DrawShowcaseControls();
                    DrawPlayback();
                }
            }
        }

        private void DrawFocusedPreview()
        {
            var observation = CurrentObservation;
            var revision = observation?.Window == this ? observation.Capture.FlowRevision : null;
            using (new EditorGUILayout.VerticalScope(MobaWorkbenchStyle.Bar))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(_focusedSkillTitle ?? $"技能 #{_focusedSkillId}", MobaWorkbenchStyle.Title, GUILayout.MinWidth(0));
                    GUILayout.FlexibleSpace();
                    var source = _flowDraft != null ? "Flow 草稿对照" : _frameRollback ? "帧同步回滚" : "已发布配置";
                    GUILayout.Label(new GUIContent(source, revision == null ? source : $"本次 Flow {MobaSkillFlowRevision.Short(revision)}"),
                        MobaWorkbenchStyle.Status(attention: _flowDraft != null), GUILayout.ExpandWidth(false));
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (_returnToExplanation != null && MobaWorkbenchStyle.Button("返回技能说明"))
                    {
                        SetPlaying(false);
                        EditorApplication.delayCall += _returnToExplanation.Invoke;
                    }
                    if (MobaWorkbenchStyle.Button("完整视图"))
                    {
                        ShowLibrary();
                        return;
                    }
                    GUILayout.FlexibleSpace();
                    var draft = _flowDraft != null;
                    if (MobaWorkbenchStyle.Button(draft ? "退出试跑" : "刷新并重跑", draft
                            ? "离开草稿对照，返回已发布预览。"
                            : "重新导入已保存资源，读取已发布配置，从第 0 帧重新采样；不会发布编辑源。", primary: true))
                        RequestFocusedRefresh();
                }
            }

            if (!_refresh && _error == null && _focusedCases.Length == 0)
            {
                EditorGUILayout.HelpBox("没有明确匹配的已保存技能用例。可在完整视图浏览其他用例。", MessageType.Info);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (_timelineTrial != null)
                    GUILayout.Label($"原用例 · {_timelineTrial.Case.Label}", EditorStyles.miniLabel);
                else if (_focusedCases.Length > 0 && GUILayout.Button(_focusedCases.FirstOrDefault(entry => entry.Path == _selection)?.Label ?? "选择用例",
                        EditorStyles.toolbarDropDown, GUILayout.MinWidth(0)))
                {
                    var menu = new GenericMenu();
                    foreach (var entry in _focusedCases)
                        menu.AddItem(new GUIContent(entry.Label.Replace('/', '／') + " · " + entry.CaseId), entry.Path == _selection,
                            () => Select(entry.Path));
                    menu.ShowAsContext();
                }
            }
            if (_flowDraft != null) DrawDraftComparison();
            DrawPlayback(compact: true);
            DrawExecutionEvidence();
            if (_flowDraft == null) DrawCaseAcceptance();
        }

        private void DrawShowcaseMenu()
        {
            var menu = new GenericMenu();
            foreach (var hero in _showcases)
                menu.AddItem(new GUIContent(hero.Label), _showcase?.Id == hero.Id, () => StartShowcase(hero.Id));
            if (_showcases.Length == 0) menu.AddDisabledItem(new GUIContent("没有可用的英雄展示清单"));
            menu.ShowAsContext();
        }

        private void DrawShowcaseControls()
        {
            var chapter = _showcase.Chapters[_showcaseChapter];
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label($"{_showcase.Label} · {_showcaseChapter + 1}/{_showcase.Chapters.Count}", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("从头展示", EditorStyles.toolbarButton)) SelectShowcaseChapter(0);
                if (GUILayout.Button("单独排查 ▾", EditorStyles.toolbarDropDown))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent("当前代表预设"), false, () => Select(chapter.Main.Path));
                    foreach (var variant in chapter.Variants)
                    {
                        var label = variant.Label.Replace('/', '／');
                        if (variant.Tags.Contains(MobaBattleScenarioCapture.FrameRollbackTag)) label = "支持回滚的分支/" + label;
                        menu.AddItem(new GUIContent(label), false, () => Select(variant.Path));
                    }
                    menu.ShowAsContext();
                }
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                for (var index = 0; index < _showcase.Chapters.Count; index++)
                {
                    var current = index == _showcaseChapter;
                    var item = _showcase.Chapters[index];
                    if (GUILayout.Toggle(current, new GUIContent(item.Label, item.Main.Label), EditorStyles.toolbarButton) && !current)
                        SelectShowcaseChapter(index);
                }
            }
        }

        private void DrawRollbackExamples()
        {
            var menu = new GenericMenu();
            foreach (var entry in GetRollbackExamples())
                foreach (var input in GetPredictionInputs(entry.Tags))
                {
                    var label = entry.Tags.Contains(MobaBattleScenarioCapture.OverlapLocalInputTag) ? "对手交互/" :
                        input == PredictionInput.LateRemote ? "迟到输入/" : "本地预测/";
                    label += entry.Label + (input == PredictionInput.LateRemote ? "" : "/" + InputLabel(input));
                    menu.AddItem(new GUIContent(label), _frameRollback && _selection == entry.Path && _predictionInput == input,
                        () => Select(entry.Path, frameRollback: true, input));
                }
            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("没有已声明的回滚用例"));
            menu.ShowAsContext();
        }

        internal static IEnumerable<PredictionInput> GetPredictionInputs(IEnumerable<string> tags)
        {
            if (!tags.Contains(MobaBattleScenarioCapture.FrameRollbackTag)) yield break;
            yield return PredictionInput.LateRemote;
            var move = tags.Contains(MobaBattleScenarioCapture.LocalMoveTag);
            var cast = tags.Contains(MobaBattleScenarioCapture.LocalCastTag);
            var activeCast = tags.Contains(MobaBattleScenarioCapture.LocalActiveCastTag);
            if (move || cast || activeCast || tags.Contains(MobaBattleScenarioCapture.LocalCastMatchTag)) yield return PredictionInput.Match;
            if (move) yield return PredictionInput.OppositeMovement;
            if (cast) yield return PredictionInput.OmitCast;
            if (activeCast) yield return PredictionInput.OmitActiveCast;
        }

        private static string InputLabel(PredictionInput input) => input switch
        {
            PredictionInput.Match => "确认一致",
            PredictionInput.OppositeMovement => "反向输入纠偏",
            PredictionInput.OmitCast => "权威未施法 · 撤销前摇",
            PredictionInput.OmitActiveCast => "权威未施法 · 撤销已执行技能",
            _ => "迟到输入补回"
        };

        private void DrawPlayback(bool compact = false)
        {
            var timeline = _pending == null ? _preview?.Timeline : null;
            var entry = _entries.Find(item => item.Path == _selection);
            if (!compact)
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(entry?.Label ?? Path.GetFileNameWithoutExtension(_selection), EditorStyles.boldLabel);
                if (_showcase == null && entry != null && GetPredictionInputs(entry.Tags).Any(input => input != PredictionInput.LateRemote) &&
                    GUILayout.Button("本地预测 ▾", GUILayout.ExpandWidth(false)))
                {
                    var menu = new GenericMenu();
                    foreach (var input in GetPredictionInputs(entry.Tags))
                        menu.AddItem(new GUIContent(InputLabel(input)), _frameRollback && _predictionInput == input,
                            () => Select(entry.Path, frameRollback: true, input));
                    menu.ShowAsContext();
                }
                if (_showcase == null && entry?.Tags.Contains(MobaBattleScenarioCapture.FrameRollbackTag) == true &&
                    GUILayout.Button(_frameRollback ? "普通预览" : "帧同步回滚", GUILayout.ExpandWidth(false)))
                    Select(entry.Path, !_frameRollback);
            }
            if (!compact && _showcase == null && entry != null && _coverage.TryGetValue(entry.Path, out var status))
                EditorGUILayout.HelpBox($"{status.Label}\n{status.Details}", MessageType.None);
            if (_error != null) EditorGUILayout.HelpBox(_error + "\n可使用原有播放入口检查受支持的游戏场景。", MessageType.Warning);
            if (timeline != null && _preview.Rollback != null) DrawRollbackDetails(entry?.Tags.Contains(CompareHealthTag) == true,
                entry?.Tags.Contains(CompareProjectileLifecycleTag) == true,
                entry?.Tags.Contains(CompareActionsTag) == true,
                entry?.Tags.Contains(MobaBattleScenarioCapture.CompareChargesTag) == true);
            var viewport = GUILayoutUtility.GetRect(100, compact ? 120 : 200, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(viewport, new Color(0.075f, 0.10f, 0.14f));
                if (_error == null && timeline != null)
                {
                    if (_preview.Rollback == null) _stage.Draw(viewport);
                    else DrawComparison(viewport);
                }
                else EditorGUI.DropShadowLabel(viewport, _pending != null || _refresh ? "正在生成预览…" : "选择已保存的技能场景");
            }
            DrawTransport(timeline);
        }

        private bool CanControlPlayback => _pending == null && _preview?.Timeline != null && _error == null;

        private void HandlePlaybackShortcut()
        {
            var input = Event.current;
            if (input.type != EventType.KeyDown || input.modifiers != EventModifiers.None ||
                EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0 || !CanControlPlayback) return;
            switch (input.keyCode)
            {
                case KeyCode.Space: TogglePlayback(); break;
                case KeyCode.LeftArrow: SeekPaused(PlaybackCursor - 1); break;
                case KeyCode.RightArrow: SeekPaused(PlaybackCursor + 1); break;
                default: return;
            }
            input.Use();
            Repaint();
        }

        private void TogglePlayback()
        {
            if (!_playing && PlaybackCursor == PlaybackEnd) Seek(0);
            SetPlaying(!_playing);
        }

        private void SeekPaused(int cursor)
        {
            SetPlaying(false);
            Seek(cursor);
        }

        private void DrawTransport(PreviewTimeline<BattlePresentationFrame> timeline)
        {
            var canControl = CanControlPlayback;
            var cursor = canControl ? PlaybackCursor : 0;
            var end = canControl ? PlaybackEnd : 0;
            using (new EditorGUILayout.VerticalScope(MobaWorkbenchStyle.Bar))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var readout = canControl ? _preview.Rollback == null
                        ? $"帧 {cursor} / {end} · {cursor / (float)timeline.TickRate:F2}s"
                        : $"步骤 {cursor + 1} / {end + 1}" : "尚无可播放帧";
                    GUILayout.Label(readout, MobaWorkbenchStyle.Status(), GUILayout.ExpandWidth(false));
                    using (new EditorGUI.DisabledScope(!canControl || end <= 0))
                    {
                        var selected = EditorGUILayout.IntSlider(cursor, 0, Mathf.Max(1, end));
                        if (canControl && end > 0 && selected != cursor) SeekPaused(selected);
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.DisabledScope(!canControl))
                {
                    if (MobaWorkbenchStyle.Button(_playing ? "暂停" : "播放", "空格：播放 / 暂停", true, GUILayout.Width(52)))
                        TogglePlayback();
                    using (new EditorGUI.DisabledScope(cursor <= 0))
                        if (MobaWorkbenchStyle.Button("−1", "←：上一个逻辑帧或回滚步骤", false, GUILayout.Width(32))) SeekPaused(cursor - 1);
                    using (new EditorGUI.DisabledScope(cursor >= end))
                        if (MobaWorkbenchStyle.Button("+1", "→：下一个逻辑帧或回滚步骤", false, GUILayout.Width(32))) SeekPaused(cursor + 1);
                    if (MobaWorkbenchStyle.Button(_showcase == null ? "重播" : "重播本章", "从起点播放当前录制，不重跑用例。"))
                    {
                        Seek(0);
                        SetPlaying(true);
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.Label("预览视口 · 非 HUD 验收", EditorStyles.miniLabel);
                }
                if (canControl && (_stage.MissingResources > 0 || _preview.InputRejections.Count > 0))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (_stage.MissingResources > 0) GUILayout.Label($"缺少表现资源 {_stage.MissingResources}", MobaWorkbenchStyle.Status(attention: true));
                        if (_preview.InputRejections.Count > 0) GUILayout.Label(new GUIContent(
                            $"输入拒绝 {_preview.InputRejections.Count}", string.Join("\n", _preview.InputRejections)), MobaWorkbenchStyle.Status(attention: true));
                    }
                }
            }
        }

        private void DrawComparison(Rect viewport)
        {
            const float gap = 4f;
            const float header = 19f;
            var width = (viewport.width - gap) * 0.5f;
            var left = new Rect(viewport.x, viewport.y + header, width, viewport.height - header);
            var right = new Rect(left.xMax + gap, left.y, width, left.height);
            var step = _playbackSteps[_rollbackCursor];
            GUI.Label(new Rect(left.x + 4, viewport.y, width - 4, header), $"客户端 · {step.LogicFrame} 帧", EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(right.x + 4, viewport.y, width - 4, header),
                $"本地权威（灰色模型）· {step.AuthorityViewFrame(_sameFrame)} 帧", EditorStyles.whiteMiniLabel);
            _stage.Draw(left);
            _authorityStage.Draw(right);
        }

        private void DrawRollbackDetails(bool compareHealth, bool compareProjectiles, bool compareActions, bool compareCharges)
        {
            var rollback = _preview.Rollback;
            var quick = EditorGUILayout.ToggleLeft(new GUIContent("快速纠正", "从预测末帧直接显示纠正后的结果，不播放恢复和重演的中间画面。仅改变预览节奏。"), _quickCorrection);
            if (quick != _quickCorrection) SetQuickCorrection(quick);
            var step = _playbackSteps[_rollbackCursor];
            var title = rollback.HasOverlappingLocalInput ? "对手交互" : InputLabel(rollback.Input);
            EditorGUILayout.LabelField($"{title} · {PhaseLabel(step.Phase)}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"客户端模拟 {step.LogicFrame}    ·    客户端已确认 {step.ConfirmedFrame}    ·    权威已结算 {step.AuthorityFrame}");
            if (compareHealth)
            {
                var health = GetComparisonHealth().Select(row => $"#{row.ActorId} {row.Client:0.##} / {row.Authority:0.##}");
                EditorGUILayout.LabelField($"生命值（客户端 / 权威）：{string.Join("    ", health)}", EditorStyles.wordWrappedMiniLabel);
            }
            if (compareProjectiles)
            {
                foreach (var row in GetComparisonProjectileLifecycle())
                    EditorGUILayout.LabelField($"实体 #{row.ActorId} · 弹体 #{row.ProjectileId}：客户端 {Describe(row.Client)} / 权威 {Describe(row.Authority)}",
                        EditorStyles.wordWrappedMiniLabel);

                static string Describe((bool ActorProjected, int? ExitFrame) state) =>
                    $"{(state.ExitFrame is int frame ? $"第 {frame} 帧退出" : "未观察到退出")}（Actor {(state.ActorProjected ? "有" : "无")}投影）";
            }
            if (compareActions)
            {
                var (client, authority) = ComparisonSamples;
                var actions = client.Actors.Join(authority.Actors, actor => actor.Projection.ActorId,
                    actor => actor.Projection.ActorId, (left, right) => (left, right));
                foreach (var (left, right) in actions)
                    if (left.Action.SkillId > 0 || right.Action.SkillId > 0 || left.Action.Path != right.Action.Path)
                        EditorGUILayout.LabelField($"实体 #{left.Projection.ActorId} 动作（客户端 / 权威）：{DescribeAction(left)} / {DescribeAction(right)}",
                            EditorStyles.wordWrappedMiniLabel);

                static string DescribeAction(BattlePresentationFrame.ActorSample actor) =>
                    string.IsNullOrEmpty(actor.Action.Path) ? "—" : actor.Action.Path;
            }
            if (compareCharges)
            {
                foreach (var (client, authority) in GetComparisonCharges())
                    EditorGUILayout.LabelField($"实体 #{client.ActorId} 槽位 {client.Slot} 充能（客户端 / 权威）：{DescribeCharge(client)} / {DescribeCharge(authority)}",
                        EditorStyles.wordWrappedMiniLabel);

                static string DescribeCharge(BattlePresentationFrame.ChargeSample sample) =>
                    $"{sample.Current}/{sample.Max}" + (sample.RecoveryRemainingMs > 0 ? $" · 回充 {sample.RecoveryRemainingMs / 1000d:0.00}s" : "");
            }
            var sameFrame = EditorGUILayout.ToggleLeft(new GUIContent("同逻辑帧对账", "右栏回看与客户端同一逻辑帧的权威样本；不改变权威结算进度。"), _sameFrame);
            if (sameFrame != _sameFrame) SetSameFrame(sameFrame);
            if (_sameFrame)
            {
                var timeline = step.UsesPredictionTrack ? rollback.Prediction : _preview.Timeline;
                var client = timeline.Frames[step.LogicFrame];
                var authority = rollback.Authority.Frames[step.LogicFrame];
                var text = MobaBattleScenarioCapture.RoleProjectionsMatch(client, authority) ? "一致" : "不同";
                if (rollback.LocalActorId > 0)
                {
                    var left = client.Actors.Single(actor => actor.Projection.ActorId == rollback.LocalActorId).Projection;
                    var right = authority.Actors.Single(actor => actor.Projection.ActorId == rollback.LocalActorId).Projection;
                    text += $" · 本地角色位置差 {Vector2.Distance(new Vector2(left.PosX, left.PosZ), new Vector2(right.PosX, right.PosZ)):F2}";
                }
                EditorGUILayout.LabelField($"角色投影（不含投射物）：{text}", EditorStyles.miniLabel);
            }
            if (rollback.FirstFeedbackFrame >= 0)
            {
                var milliseconds = (rollback.ReplayTarget + 1 - rollback.FirstFeedbackFrame) * 1000d / _preview.Timeline.TickRate;
                EditorGUILayout.LabelField($"本地首反馈 {rollback.FirstFeedbackFrame} 帧 · 比结算到达客户端早约 {milliseconds:F0} ms（模拟）", EditorStyles.miniLabel);
            }
            if (rollback.HasOverlappingLocalInput)
            {
                var result = rollback.LocalAuthorityDisposition switch
                {
                    AbilityKit.Demo.Moba.Services.MobaFrameInputDisposition.Executed => "执行",
                    AbilityKit.Demo.Moba.Services.MobaFrameInputDisposition.Rejected => "拒绝",
                    _ => "无执行结论"
                };
                var status = step.AuthorityFrame < rollback.LocalInputFrame ? "尚未结算" : result;
                EditorGUILayout.LabelField($"对手输入 {rollback.LateInputFrame} 帧 · 本地输入 {rollback.LocalInputFrame} 帧 · 权威侧 {status}", EditorStyles.miniLabel);
            }
            EditorGUILayout.HelpBox(step.Phase switch
            {
                RollbackPhase.Prediction when rollback.HasOverlappingLocalInput => "客户端尚未收到对手输入，先响应本地操作；右侧按原顺序结算两人的输入。",
                RollbackPhase.Prediction => rollback.Input == PredictionInput.LateRemote
                    ? "客户端未收到迟到输入，先按空输入前推；右侧权威正常执行。"
                    : "客户端不等权威确认，先执行本地输入；右侧是权威实际结算结果。",
                RollbackPhase.AuthorityMatch => "结算到达，输入一致；保留既有预测，不回滚或重复起手。",
                RollbackPhase.LateAuthority => $"结算到达：第 {rollback.LateInputFrame} 帧的权威执行项（{rollback.AuthorityCommandCount} 条）与预测不匹配。",
                RollbackPhase.Restore => "左侧回看实际恢复的检查点；默认对照下右侧权威保持已结算位置。",
                RollbackPhase.Replay => "客户端按权威输入和保留的本地输入逐帧重演。",
                RollbackPhase.CaughtUp when _quickCorrection && rollback.Input != PredictionInput.Match => "已直接显示纠正结果；中间恢复和重演画面未播放。同帧角色投影与本地权威一致。",
                RollbackPhase.CaughtUp => "延迟后缀全部确认，同帧角色投影与本地权威一致。",
                RollbackPhase.Settlement => "恢复正常确认推进，继续显示技能表现与结算。",
                _ => _quickCorrection ? "快速模式保留预测和追平画面，不展开回滚过程。" : "双世界按观察步骤对照。播放会在结算到达、恢复与追平时暂停。"
            }, MessageType.Info);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                foreach (var phase in new[] { RollbackPhase.Prediction, RollbackPhase.AuthorityMatch, RollbackPhase.LateAuthority, RollbackPhase.Restore,
                             RollbackPhase.Replay, RollbackPhase.CaughtUp, RollbackPhase.Settlement })
                {
                    for (var index = 0; index < _playbackSteps.Count; index++)
                    {
                        if (_playbackSteps[index].Phase != phase) continue;
                        if (phase == RollbackPhase.Prediction && rollback.FirstFeedbackFrame >= 0 &&
                            _playbackSteps[index].LogicFrame != rollback.FirstFeedbackFrame) continue;
                        var label = phase == RollbackPhase.Prediction && rollback.FirstFeedbackFrame >= 0 ? "首反馈" : PhaseLabel(phase);
                        if (GUILayout.Button(label, EditorStyles.toolbarButton))
                        {
                            SetPlaying(false);
                            Seek(index);
                        }
                        break;
                    }
                }
            }
        }

        private static string PhaseLabel(RollbackPhase phase) => phase switch
        {
            RollbackPhase.Prediction => "预测前推",
            RollbackPhase.AuthorityMatch => "结算一致",
            RollbackPhase.LateAuthority => "输入失配",
            RollbackPhase.Restore => "恢复检查点",
            RollbackPhase.Replay => "逐帧重演",
            RollbackPhase.CaughtUp => "追平确认",
            RollbackPhase.Settlement => "技能结算",
            _ => "正常确认"
        };
    }
}
#endif

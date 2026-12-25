using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Platform.Unity.Presentation;
using AbilityKit.Protocol.Moba;
using AbilityKit.World.ECS;
using UnityEngine;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow
{
    public sealed class BattleHudFeature : IGamePhaseFeature
    {
        private readonly GameplayPresentationModuleRegistry _gameplayModules;
        private IBattleHudPresentationPort _ctx;
        private IBattleHudInputSink _hudInput;
        private Camera _camera;

        private EC.IEntity _hudNode;

        private BattleHudConfig _config;
        private BattleHudBinder _binder;
        private BattleHudCanvasController _canvasController;
        private BattleNetworkHud _networkHud;
        private BattleHudInputController _inputController;
        private BattleHudSnapshotController _snapshotController;
        private BattleHudSkillFailurePresenter _skillFailurePresenter;
        private IGameplayHudModule _gameplayHud;
        private string _gameplayHudModuleId;
        private BattleGameplayPresentationState _gameplayHudState;
        private BattleHudEntityLifecycleBinding _entityLifecycle;
        private BattlePresentationSessionContext _presentation;
        private readonly BattlePresentationSessionResolver _presentationSessions =
            new BattlePresentationSessionResolver(
                new BattlePresentationSessionFactory(UnityBattlePresentationDataSource.Shared));
        private readonly BattleHudFeatureControllerFactory _controllers = new BattleHudFeatureControllerFactory();
        private readonly BattleHudSessionModel _session = new BattleHudSessionModel();

        private BattleHudAimPreview _aimPreview;
        private long _snapshotConsumerRevision;

        public BattleHudFeature()
            : this(null)
        {
        }

        internal BattleHudFeature(GameplayPresentationModuleRegistry gameplayModules)
        {
            _gameplayModules = gameplayModules ?? GameplayPresentationModuleRegistry.Default;
        }

        public void OnAttach(in GamePhaseContext ctx)
        {
            try
            {
                _ctx = ctx.RequireFeature<IBattleHudPresentationPort>(nameof(BattleHudFeature));
                _hudInput = ctx.RequireFeature<IBattleHudInputSink>(nameof(BattleHudFeature));
                _camera = Camera.main;
                _config = BattleHudConfig.Default;
                _presentation = _presentationSessions.Resolve(ctx);
                SynchronizeSessionFromContext();

                if (_ctx != null && _ctx.EntityNode.IsValid)
                    _hudNode = _ctx.EntityNode.AddChild("BattleHud");

                _canvasController = _controllers.CreateCanvas();
                _canvasController.Create("BattleHudCanvas");
                if (_ctx is BattleContext battle && battle.Plan.HostMode == BattleHostMode.GatewayRemote)
                    _networkHud = new BattleNetworkHud(_canvasController.Root, battle);
                _binder = _controllers.CreateBinder(_config, _canvasController.Root, _camera, _ctx);
                EnsureGameplayHudModule(ctx.GameplayPresentation);
                _skillFailurePresenter = _controllers.CreateSkillFailures();
                _skillFailurePresenter.Bind(_ctx, _canvasController.Root);
                CreateInputController();
                _aimPreview ??= _controllers.CreateAimPreview();
                _inputController.SkillPreviewPressed += OnSkillPreviewPressed;
                _inputController.SkillPreviewReleased += OnSkillPreviewReleased;
                ApplyLaunchSpecSkillTemplates();
                SubscribeEntityLifecycle();
                SubscribeSnapshots();
            }
            catch (Exception attachFailure)
            {
                Debug.LogWarning($"[BattleHudFeature] Attach failed: {attachFailure}");
                try { OnDetach(ctx); }
                catch (Exception cleanupFailure)
                {
                    throw new AggregateException("HUD attach and rollback failed.",
                        attachFailure, cleanupFailure);
                }
                throw;
            }
        }

        public void OnDetach(in GamePhaseContext ctx)
        {
            _snapshotConsumerRevision++;
            var context = ctx;
            BattleFeatureResourceCleanup.ReleaseAll(
                () => { _networkHud?.Dispose(); _networkHud = null; },
                () => { _snapshotController?.Dispose(); _snapshotController = null; },
                () => { _entityLifecycle?.Dispose(); _entityLifecycle = null; },
                () => { _binder?.Clear(); _binder = null; },
                () => { _skillFailurePresenter?.Dispose(); _skillFailurePresenter = null; },
                () =>
                {
                    _gameplayHud?.Dispose();
                    _gameplayHud = null;
                    _gameplayHudModuleId = null;
                    _gameplayHudState = null;
                },
                () => { _inputController?.Dispose(); _inputController = null; },
                () => { _aimPreview?.Clear(); _aimPreview = null; },
                () => _session.Reset(),
                () => { _canvasController?.Dispose(); _canvasController = null; },
                () => { if (_hudNode.IsValid) _hudNode.Destroy(); _hudNode = default; },
                () => { _presentationSessions.Release(context, _presentation); _presentation = null; },
                () => { _ctx = null; _hudInput = null; _camera = null; });
        }

        public void Tick(in GamePhaseContext ctx, float deltaTime)
        {
            if (_binder == null) return;

            _networkHud?.Refresh();
            EnsureSnapshotSubscription();
            EnsureLocalControlSkillTemplates();
            EnsureGameplayHudModule(ctx.GameplayPresentation);
            _gameplayHud?.SetLocalActorId(_session.LocalActorId);
            _skillFailurePresenter?.Tick(deltaTime);
            _binder.Tick(deltaTime);
            _aimPreview ??= _controllers.CreateAimPreview();
            _aimPreview.SetSkillSpecs(_inputController?.SkillSpecs);
            _aimPreview.SetSkillLevels(_inputController?.SkillLevels);
            _aimPreview.Tick(_ctx, deltaTime);
        }

        private void CreateInputController()
        {
            var cameraTransform = _camera != null ? _camera.transform : null;
            _inputController = _controllers.CreateInput(
                _hudInput,
                _canvasController.Root,
                _canvasController.Canvas,
                cameraTransform,
                _presentation?.Resources);
            _inputController.Ensure();
        }

        public void RefreshLocalControlSkillTemplates()
        {
            SynchronizeSessionFromContext();
            ApplyLaunchSpecSkillTemplates();
        }

        private void EnsureLocalControlSkillTemplates()
        {
            SynchronizeSessionFromContext();
            if (_session.RequiresLoadoutBinding)
            {
                ApplyLaunchSpecSkillTemplates();
            }
        }

        private void ApplyLaunchSpecSkillTemplates()
        {
            if (_ctx == null) return;
            if (_ctx.Plan.UsesStateSyncAuthority && _ctx.LocalActorId <= 0)
            {
                _inputController?.ClearSkillBinding();
                _session.MarkLoadoutBound();
                _aimPreview?.Clear();
                return;
            }
            var launchSpec = _ctx.Plan.LaunchSpec;
            /*
             * 完整权威名单可以晚于启动载荷到达，也可以替换启动名单。
             * 判断与模板投影使用同一份有效名单，避免启动时无玩家而永久跳过绑定。
             */
            var effectivePlayers = _ctx.BuildEffectivePlayerLoadouts();
            if (effectivePlayers == null || effectivePlayers.Length == 0) return;

            var worldId = !string.IsNullOrEmpty(_ctx.Plan.World.WorldId)
                ? _ctx.Plan.World.WorldId
                : launchSpec.WorldId;

            var res = new BattleEnterGameSnapshot(
                worldId,
                launchSpec.LocalPlayerId.Value,
                _session.LocalActorId,
                launchSpec.RandomSeed,
                launchSpec.TickRate,
                launchSpec.InputDelayFrames,
                playersLoadout: BattleEnterGameSnapshotMapper.MapLoadouts(
                effectivePlayers));

            ApplySkillButtonTemplates(res);
        }

        private void SubscribeEntityLifecycle()
        {
            _entityLifecycle ??= _controllers.CreateEntityLifecycle();
            _entityLifecycle.Bind(_ctx, _binder);
        }

        private void EnsureGameplayHudModule(BattleGameplayPresentationState state)
        {
            if (state == null || _canvasController == null) return;
            var moduleId = state.HudModuleId;
            if (string.IsNullOrWhiteSpace(moduleId)) return;
            if (_gameplayHud != null && _gameplayHudModuleId == moduleId &&
                ReferenceEquals(_gameplayHudState, state)) return;
            var next = _gameplayModules.CreateHud(moduleId);
            try
            {
                next.Bind(_canvasController.Root, state);
                next.SetLocalActorId(_session.LocalActorId);
                /*
                 * 旧模块释放成功前，新模块仍由本次准备过程拥有；
                 * 任何交接失败都释放新模块，避免遗留 UI 与状态订阅。
                 */
                _gameplayHud?.Dispose();
            }
            catch (Exception bindFailure)
            {
                try { next.Dispose(); }
                catch (Exception cleanupFailure)
                {
                    throw new AggregateException("HUD module binding and rollback failed.",
                        bindFailure, cleanupFailure);
                }
                throw;
            }
            _gameplayHud = next;
            _gameplayHudModuleId = moduleId;
            _gameplayHudState = state;
        }

        private void SubscribeSnapshots()
        {
            _snapshotController = _controllers.CreateSnapshots();
            EnsureSnapshotSubscription();
        }

        private bool EnsureSnapshotSubscription()
        {
            if (_snapshotController == null || _snapshotController.IsBoundTo(_ctx)) return false;

            _snapshotConsumerRevision++;
            _snapshotController.Bind(_ctx, OnEnterGameSnapshot, OnDamageEventSnapshot,
                OnSkillStateSnapshot, null, OnPresentationCueSnapshot);
            _binder?.ResetOverheadBaseline();
            _snapshotController.BindOverhead(_ctx,
                (frame, data) => _binder?.OnActorIndicators(frame, data, _session.LocalActorId),
                (frame, data) => _binder?.OnActorSpawns(frame, data),
                (frame, data) => _binder?.OnActorDespawns(frame, data),
                (frame, data) => _binder?.OnShieldStates(frame, data));
            return RequestPresentationBaseline();
        }

        /// <summary>Enables the opt-in L1 HUD/input capture for local diagnosis.</summary>
        public bool TryStartInputCapture(string rootDirectory, string caseId, string runId, out string error)
        {
            if (_inputController == null)
            {
                error = "Battle HUD input controller is not attached.";
                return false;
            }
            return _inputController.TryStartCapture(rootDirectory, caseId, runId, out error);
        }

        /// <summary>Stops the current diagnostic capture and closes its manifest.</summary>
        public void StopInputCapture()
        {
            _inputController?.StopCapture();
        }

        /// <summary>Adds a human-readable marker to the active diagnostic capture.</summary>
        public void MarkInputCapture(string label, int frame)
        {
            _inputController?.MarkCapture(label, frame);
        }

        public bool IsInputCaptureActive => _inputController?.IsCaptureActive == true;

        /// <summary>
        /// StateSync 请求会话向当前 HUD 初始化最近成功提交的持久截面。
        /// FrameSync 沿用世界后续采集请求；返回真不代表两条链具有相同投递时机。
        /// </summary>
        public bool RefreshPresentationState()
        {
            if (_snapshotController?.IsBoundTo(_ctx) != true)
                return EnsureSnapshotSubscription();
            return RequestPresentationBaseline();
        }

        private bool RequestPresentationBaseline()
        {
            if (_ctx?.Plan.UsesStateSyncAuthority == true)
            {
                if (_ctx is not IBattleHudCommittedStateSource source) return false;
                var stateContext = _ctx;
                var controller = _snapshotController;
                var binder = _binder;
                var input = _inputController;
                var revision = ++_snapshotConsumerRevision;
                return source.TryInitializeCommittedHud(
                    () => ReferenceEquals(_ctx, stateContext) && ReferenceEquals(_snapshotController, controller) &&
                        ReferenceEquals(_binder, binder) && ReferenceEquals(_inputController, input) &&
                        revision == _snapshotConsumerRevision && controller?.IsBoundTo(stateContext) == true,
                    ApplyCommittedHudInitialization);
            }
            if (_ctx is not BattleContext context || !context.TryGetRuntimeWorld(out var world) || world?.Services == null ||
                !world.Services.TryResolve(out MobaSnapshotRouter router) || router == null ||
                !router.RequestActiveBaseline())
                return false;

            _binder?.ClearPresentationCues();
            _inputController?.ClearPresentationCues();
            return true;
        }

        private void ApplyCommittedHudInitialization(int frame, WorldStateSnapshot snapshot)
        {
            switch (snapshot.OpCode)
            {
                case MobaOpCodes.Snapshot.SkillState:
                    OnSkillStateSnapshot(SkillStateSnapshotDecoder.Decode(snapshot.Payload));
                    break;
                case MobaOpCodes.Snapshot.PresentationCue:
                    var cues = PresentationCueSnapshotDecoder.Decode(snapshot.Payload);
                    _binder?.OnPresentationCues(cues, initializePersistentState: true);
                    _inputController?.ApplyBuffCues(cues, _session.LocalActorId);
                    break;
                case MobaOpCodes.Snapshot.ShieldState:
                    _binder?.OnShieldStates(frame, ShieldStateSnapshotDecoder.Decode(snapshot.Payload));
                    break;
                case MobaOpCodes.Snapshot.ActorIndicatorState:
                    _binder?.OnActorIndicators(frame, ActorIndicatorSnapshotDecoder.Decode(snapshot.Payload), _session.LocalActorId);
                    break;
            }
        }

        private void OnEnterGameSnapshot(BattleEnterGameSnapshot res)
        {
            if (_ctx == null) return;
            SynchronizeSessionFromContext();
            _session.ApplyEnterGameSnapshot(res.PlayerId, res.LocalActorId);
            PublishLocalActorId();

            if (!_session.ShouldUseEnterGameLoadout(
                    res.PlayerId,
                    !string.IsNullOrEmpty(_ctx.LocalControlPlayerId)))
            {
                ApplyLaunchSpecSkillTemplates();
                return;
            }

            ApplySkillButtonTemplates(res);
        }

        private void ApplySkillButtonTemplates(BattleEnterGameSnapshot res)
        {
            if (_inputController == null ||
                !_inputController.ApplySkillButtonTemplates(res, _session.LocalPlayerId))
            {
                return;
            }

            _session.MarkLoadoutBound();
            _aimPreview?.SetSkillSpecs(_inputController.SkillSpecs);
        }

        private void OnDamageEventSnapshot(DamageEventData[] entries)
        {
            if (entries == null || entries.Length == 0) return;
            _binder?.OnDamageEvents(entries);
        }

        private void OnSkillStateSnapshot(SkillStateData[] entries)
        {
            if (_ctx == null || entries == null) return;
            EnsureLocalControlSkillTemplates();
            System.Predicate<SkillStateData> matchesLoadout = null;
            if (_inputController != null)
            {
                matchesLoadout = _inputController.SkillStateMatchesTemplate;
            }

            var localActorId = _ctx.Plan.UsesStateSyncAuthority ? _ctx.LocalActorId :
                _session.ResolveLocalActorId(entries, matchesLoadout);
            PublishLocalActorId();

            _binder?.OnSkillStates(entries, localActorId);

            if (entries.Length > 0 && _inputController != null && _inputController.ApplySkillStates(entries, localActorId))
                _aimPreview?.SetSkillSpecs(_inputController.SkillSpecs);
        }

        private void OnPresentationCueSnapshot(PresentationCueData[] entries)
        {
            if (entries == null || entries.Length == 0) return;
            _binder?.OnPresentationCues(entries, preserveIndicators: _ctx.Plan.UsesStateSyncAuthority);
            _inputController?.ApplyBuffCues(entries, _session.LocalActorId);
        }

        private void OnSkillPreviewPressed(int slot) => _aimPreview?.ShowPressed(slot, _ctx);
        private void OnSkillPreviewReleased(int slot) => _aimPreview?.HidePressed(slot);

        private void OnShieldStateSnapshot(ShieldStateData[] entries)
        {
            _binder?.OnShieldStates(entries);
        }

        private void SynchronizeSessionFromContext()
        {
            if (_ctx == null) return;
            _session.Synchronize(
                _ctx.ResolveLocalControlPlayerId(),
                _ctx.LocalActorId,
                _ctx.RuntimePlayerLoadoutRevision);
        }

        private void PublishLocalActorId()
        {
            if (_ctx != null && !_ctx.Plan.UsesStateSyncAuthority && _ctx.LocalActorId <= 0 && _session.LocalActorId > 0)
            {
                _ctx.LocalActorId = _session.LocalActorId;
            }
        }

    }

    internal sealed class BattleHudFeatureControllerFactory
    {
        public BattleHudCanvasController CreateCanvas()
        {
            return new BattleHudCanvasController();
        }

        public BattleHudBinder CreateBinder(
            BattleHudConfig config,
            RectTransform root,
            Camera camera,
            IBattleEntityContext ctx)
        {
            return new BattleHudBinder(config, root, camera, ctx);
        }

        public BattleHudInputController CreateInput(
            IBattleHudInputSink hudInput,
            RectTransform root,
            Canvas canvas,
            Transform cameraTransform,
            BattleViewResourceProvider resources)
        {
            return new BattleHudInputController(hudInput, root, canvas, cameraTransform, resources);
        }

        public BattleHudEntityLifecycleBinding CreateEntityLifecycle()
        {
            return new BattleHudEntityLifecycleBinding();
        }

        public BattleHudSnapshotController CreateSnapshots()
        {
            return new BattleHudSnapshotController();
        }

        public BattleHudAimPreview CreateAimPreview()
        {
            var resources = BattleViewResourceProvider.Default;
            return new BattleHudAimPreview(
                objects: new BattleHudAimPreviewObjectFactory(vfxId => resources.CreateVfxGo(vfxId)),
                resources: resources);
        }

        public BattleHudSkillFailurePresenter CreateSkillFailures()
        {
            return new BattleHudSkillFailurePresenter();
        }
    }

    internal static class BattleFeatureResourceCleanup
    {
        internal static void ReleaseAll(params Action[] releases)
        {
            List<Exception> failures = null;
            foreach (var release in releases)
            {
                try { release(); }
                catch (Exception exception)
                {
                    failures ??= new List<Exception>();
                    failures.Add(exception);
                }
            }
            if (failures != null)
                throw new AggregateException("Battle feature cleanup failed.", failures);
        }
    }
}

using System;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.ECS;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Editor.Diagnostics;

namespace AbilityKit.Game.Editor
{
    internal readonly struct BattleDebugContext
    {
        public BattleDebugContext(
            IBattleDebugFacade facade,
            BattleDebugEntityId selectedId,
            IUnitFacade selectedUnit,
            Action requestRepaint,
            Action<long> selectActor = null,
            Action<long, long> openTrace = null,
            Action<long> openEvents = null,
            Action<BattleDiagnosticEvent> openEvent = null,
            Action openRecentFailures = null,
            Action<BattleDebugConfigReference> openConfig = null,
            Func<int, bool> seekReplayFrame = null,
            IBattleDiagnosticReadOnlySession diagnosticSession = null,
            MobaSkillCastRuntimeService skillRuntimeService = null,
            BattleDebugDiagnosticSessionResolution diagnosticResolution = default,
            bool isOffline = false,
            BattleDiagnosticWorkspaceState workspaceState = null,
            float availableContentWidth = 0f,
            Action<BattleContext> onHashMismatchChanged = null,
            Action<BattleDiagnosticTraceNodeSummary, long> openTraceActorAttributes = null,
            Action refreshPanels = null,
            Action<BattleDiagnosticSelection> openObject = null,
            BattleOfflineObjectIndex objectIndex = null,
            BattleOfflineTraceSequence traceSequence = null,
            Action focusTrace = null,
            Action<BattleDiagnosticTraceNodeSummary> openTriggerTrace = null,
            Action<BattleDiagnosticTraceNodeSummary, bool> openTriggerFlow = null)
        {
            Facade = facade;
            SelectedId = selectedId;
            SelectedUnit = selectedUnit;
            RequestRepaint = requestRepaint;
            SelectActor = selectActor;
            OpenTrace = openTrace;
            OpenEvents = openEvents;
            OpenEvent = openEvent;
            OpenRecentFailures = openRecentFailures;
            OpenConfig = openConfig;
            SeekReplayFrame = seekReplayFrame;
            DiagnosticSession = diagnosticSession;
            SkillRuntimeService = skillRuntimeService;
            DiagnosticResolution = diagnosticResolution;
            IsOffline = isOffline;
            WorkspaceState = workspaceState;
            AvailableContentWidth = availableContentWidth;
            OnHashMismatchChanged = onHashMismatchChanged;
            OpenTraceActorAttributes = openTraceActorAttributes;
            RefreshPanels = refreshPanels;
            OpenObject = openObject;
            ObjectIndex = objectIndex;
            TraceSequence = traceSequence;
            FocusTrace = focusTrace;
            OpenTriggerTrace = openTriggerTrace;
            OpenTriggerFlow = openTriggerFlow;
        }

        public IBattleDebugFacade Facade { get; }
        public BattleDebugEntityId SelectedId { get; }
        public IUnitFacade SelectedUnit { get; }
        public Action RequestRepaint { get; }
        public Action<long> SelectActor { get; }
        public Action<long, long> OpenTrace { get; }
        public Action<long> OpenEvents { get; }
        public Action<BattleDiagnosticEvent> OpenEvent { get; }
        public Action OpenRecentFailures { get; }
        public Action<BattleDebugConfigReference> OpenConfig { get; }
        public Func<int, bool> SeekReplayFrame { get; }
        public IBattleDiagnosticReadOnlySession DiagnosticSession { get; }
        public MobaSkillCastRuntimeService SkillRuntimeService { get; }
        public BattleDebugDiagnosticSessionResolution DiagnosticResolution { get; }
        public bool IsOffline { get; }
        public BattleDiagnosticWorkspaceState WorkspaceState { get; }
        public float AvailableContentWidth { get; }
        public Action<BattleContext> OnHashMismatchChanged { get; }
        public Action<BattleDiagnosticTraceNodeSummary, long> OpenTraceActorAttributes { get; }
        internal Action RefreshPanels { get; }
        internal Action<BattleDiagnosticSelection> OpenObject { get; }
        internal BattleOfflineObjectIndex ObjectIndex { get; }
        internal BattleOfflineTraceSequence TraceSequence { get; }
        internal Action FocusTrace { get; }
        internal Action<BattleDiagnosticTraceNodeSummary> OpenTriggerTrace { get; }
        internal Action<BattleDiagnosticTraceNodeSummary, bool> OpenTriggerFlow { get; }

        public bool HasSelection => SelectedId.IsValid;
        public bool HasRuntimeSelection => SelectedId.IsValid && SelectedUnit != null;

        public BattleDebugContext WithAvailableContentWidth(float availableContentWidth)
        {
            return new BattleDebugContext(
                Facade,
                SelectedId,
                SelectedUnit,
                RequestRepaint,
                SelectActor,
                OpenTrace,
                OpenEvents,
                OpenEvent,
                OpenRecentFailures,
                OpenConfig,
                SeekReplayFrame,
                DiagnosticSession,
                SkillRuntimeService,
                DiagnosticResolution,
                IsOffline,
                WorkspaceState,
                availableContentWidth,
                OnHashMismatchChanged,
                OpenTraceActorAttributes,
                RefreshPanels,
                OpenObject,
                ObjectIndex,
                TraceSequence,
                FocusTrace,
                OpenTriggerTrace,
                OpenTriggerFlow);
        }
    }
}

using AbilityKit.Ability.Share.ECS;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Game.Battle;

namespace AbilityKit.Game.Editor
{
    internal enum BattleDebugWorkspace
    {
        Actor = 0,
        Diagnostics = 1
    }

    internal interface IBattleDebugPanel
    {
        string Name { get; }
        int Order { get; }

        bool IsVisible(in BattleDebugContext ctx);

        void Draw(in BattleDebugContext ctx);
    }

    internal interface IBattleDebugPanelLayout
    {
        BattleDebugWorkspace Workspace { get; }
        bool OwnsScrollView { get; }
    }

    internal interface IBattleDebugPanelSessionCleanup
    {
        void ClearSessionState();
    }

    internal interface IBattleDebugTraceTarget
    {
        void OpenTrace(long rootContextId, long contextId);
    }

    internal interface IBattleDebugEventsTarget
    {
        void OpenForActor(long actorId, bool allCategories = false);
        void OpenEvent(
            in BattleDiagnosticEvent diagnosticEvent,
            BattleDiagnosticWorkspaceState workspaceState);
        void OpenRecentFailures();
        void OpenTriggerFlow(in BattleDiagnosticTraceNodeSummary node, bool sameRoot);
        void OpenTriggerEvidence(in BattleDiagnosticEvent evidence, BattleDiagnosticWorkspaceState workspaceState);
    }
}

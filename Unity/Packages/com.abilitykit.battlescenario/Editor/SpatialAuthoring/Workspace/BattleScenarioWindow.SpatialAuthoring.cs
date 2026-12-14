#if UNITY_EDITOR
#nullable enable
using System.Linq;
using UnityEditor;

namespace AbilityKit.BattleScenario.Editor
{
    public sealed partial class BattleScenarioWindow
    {
        private SpatialWorkspace? _spatialWorkspace;

        internal SpatialDraft BuildSpatialDraft()
        {
            var steps = _workspaceSteps.Where(step => step.Source == _authoring).ToArray();
            return new SpatialDraft(_setup, _timeline, _authoring,
                steps.SelectMany(step => step.Outputs(BattleBlockSection.Setup)),
                steps.Where(step => step.Block is not CastSkillBlock).SelectMany(step => step.Outputs(BattleBlockSection.Timeline)),
                !string.IsNullOrWhiteSpace(_scenarioRef), PushUndo);
        }

        private bool DrawSpatialAuthoring(float width)
        {
            if (_workspacePage != WorkspacePage.Environment && _workspacePage != WorkspacePage.Input) return false;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ReleaseSpatialAuthoring();
                return false;
            }

            var input = _workspacePage == WorkspacePage.Input;
            var workspace = _spatialWorkspace ??= new SpatialWorkspace();
            if (!workspace.DrawSwitcher(input, _undoStack.Count > 0, Undo)) return false;
            workspace.Draw(width, position.height - 132f, BuildSpatialDraft(), input, Repaint);
            return true;
        }

        private void ReleaseSpatialAuthoring()
        {
            _spatialWorkspace?.Dispose();
            _spatialWorkspace = null;
        }
    }
}
#endif

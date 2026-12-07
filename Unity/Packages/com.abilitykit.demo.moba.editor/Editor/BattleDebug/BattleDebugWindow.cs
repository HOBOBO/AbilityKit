using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 观察实时战斗与回放；离线分析由独立窗口承载。
    /// </summary>
    public sealed class BattleDebugWindow : EditorWindow
    {
        [SerializeField] private bool _showSceneOverlay;
        private BattleDebugViewer _viewer;

        [MenuItem("Tools/AbilityKit/示例/MOBA/战斗/战斗调试")]
        private static void Open() => GetWindow<BattleDebugWindow>("战斗调试");

        private void OnEnable()
        {
            wantsMouseMove = true;
            _viewer = new BattleDebugViewer(this, live: true, openAnalysis: BattleAnalysisWindow.Open)
            {
                ShowSceneOverlay = _showSceneOverlay,
            };
            EditorApplication.update += _viewer.Tick;
        }

        private void OnDisable()
        {
            if (_viewer == null) return;
            EditorApplication.update -= _viewer.Tick;
            _viewer.Dispose();
            _viewer = null;
        }

        private void OnGUI()
        {
            if (_viewer == null) return;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("触发器分析", EditorStyles.toolbarButton)) BattleAnalysisWindow.OpenLiveTriggers();
            }
            _viewer.Draw();
            _showSceneOverlay = _viewer.ShowSceneOverlay;
        }
    }
}

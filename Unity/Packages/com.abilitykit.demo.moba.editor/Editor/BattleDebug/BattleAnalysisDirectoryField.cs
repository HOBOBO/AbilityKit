using System.IO;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 绘制只读目录字段和选择按钮。取消选择不提交，目录用途与提交后的动作由页签决定。
    /// </summary>
    internal static class BattleAnalysisDirectoryField
    {
        internal static bool TryDraw(string label, string dialogTitle, string currentPath, out string selectedPath)
        {
            selectedPath = null;
            GUILayout.Label(label, GUILayout.Width(62));
            EditorGUILayout.SelectableLabel(currentPath, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            if (!GUILayout.Button("选择…", GUILayout.Width(64))) return false;
            var chosen = EditorUtility.OpenFolderPanel(dialogTitle, Directory.Exists(currentPath) ? currentPath : string.Empty, string.Empty);
            if (string.IsNullOrEmpty(chosen)) return false;
            selectedPath = Path.GetFullPath(chosen);
            return true;
        }
    }
}

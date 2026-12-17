#if UNITY_EDITOR
using System.Collections.Generic;
using AbilityKit.Ability.Editor.Utilities;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Windows
{
    /// <summary>
    /// 展示可定位的模块引用，以及不参与重构的外部调用方查询结果。
    /// </summary>
    internal sealed class TriggerAuthoringReferenceWindow : EditorWindow
    {
        private readonly List<TriggerAuthoringReference> _references = new List<TriggerAuthoringReference>();
        private readonly List<TriggerAuthoringExternalReference> _externalLocations = new List<TriggerAuthoringExternalReference>();
        private readonly List<string> _externalErrors = new List<string>();
        private readonly List<TriggerAuthoringDiagnostic> _review = new List<TriggerAuthoringDiagnostic>();
        private bool _showExternal;
        private Vector2 _scroll;
        private string _title;

        internal static void Show(List<TriggerAuthoringReference> references, string title,
            IReadOnlyList<TriggerAuthoringExternalReference> externalLocations = null, IReadOnlyList<string> externalErrors = null,
            IReadOnlyList<TriggerAuthoringDiagnostic> review = null)
        {
            var window = GetWindow<TriggerAuthoringReferenceWindow>(utility: true);
            window.titleContent = new GUIContent("触发器引用");
            window._references.Clear();
            if (references != null) window._references.AddRange(references);
            window._externalLocations.Clear();
            window._externalErrors.Clear();
            window._review.Clear();
            if (review != null) window._review.AddRange(review);
            window._showExternal = externalLocations != null;
            if (externalLocations != null) window._externalLocations.AddRange(externalLocations);
            if (externalErrors != null) window._externalErrors.AddRange(externalErrors);
            window._scroll = Vector2.zero;
            window._title = title ?? "引用";
            window.minSize = new Vector2(480f, 200f);
            window.Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField(_title, EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"模块内引用：{_references.Count} 处", EditorStyles.miniLabel);
            GUILayout.Space(4f);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_review.Count > 0)
            {
                EditorGUILayout.LabelField("载荷字段核对（重新打开引用可刷新）", EditorStyles.miniBoldLabel);
                foreach (var diagnostic in _review)
                    EditorGUILayout.HelpBox(string.IsNullOrEmpty(diagnostic.Path) ? diagnostic.Message : $"{diagnostic.Path}\n{diagnostic.Message}",
                        diagnostic.Severity == TriggerAuthoringDiagnosticSeverity.Info ? MessageType.Info : MessageType.Warning);
            }
            if (_references.Count == 0)
            {
                EditorGUILayout.HelpBox(TriggerAuthoringEditorIntegration.T("no-references"), MessageType.Info);
            }
            for (var i = 0; i < _references.Count; i++)
            {
                var reference = _references[i];
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUILayout.Label(reference.BuildLabel(), EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(TriggerAuthoringEditorIntegration.T("select"), EditorStyles.miniButton, GUILayout.Width(52f)))
                {
                    Selection.activeObject = reference.Module;
                    EditorGUIUtility.PingObject(reference.Module);
                }
                EditorGUILayout.EndHorizontal();
            }
            if (_showExternal)
            {
                GUILayout.Space(8f);
                EditorGUILayout.LabelField($"外部调用方（只读）：{_externalLocations.Count} 处", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("仅显示项目扩展已索引的发布配置，不含未发布草稿或未纳入索引的调用方。查询结果不参与改号或删除。", MessageType.Info);
                if (_externalLocations.Count == 0 && _externalErrors.Count == 0)
                    EditorGUILayout.LabelField("在已索引的配置中未找到外部调用方。", EditorStyles.miniLabel);
                foreach (var location in _externalLocations)
                {
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField(location.Label, EditorStyles.wordWrappedLabel);
                    if (!string.IsNullOrEmpty(location.Note))
                        EditorGUILayout.LabelField(location.Note, EditorStyles.wordWrappedMiniLabel);
                    if (location.Navigate != null && GUILayout.Button(location.NavigationLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += () => location.Navigate();
                    EditorGUILayout.EndVertical();
                }
                foreach (var error in _externalErrors)
                    EditorGUILayout.HelpBox("外部调用方查询失败：" + error, MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif

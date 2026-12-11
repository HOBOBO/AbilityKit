using System.IO;
using AbilityKit.ExcelSync.Editor.DataBrowser;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.ExcelSync.Editor
{
    /// <summary>
    /// 由表资产的自定义 Inspector 显式接入的只读同步摘要，不接管资产字段或写入流程。
    /// </summary>
    public sealed class ExcelSyncInspectorPanel
    {
        private bool _showPaths;

        /// <summary>
        /// 显示当前持久化表资产关联的基线和工作簿；只有显式打开对比时才读取表内容。
        /// </summary>
        public void Draw(ScriptableObject table, string usageNote = null)
        {
            if (table == null) return;
            var baselinePath = ScriptableObjectExcelSync.GetBaselineAssetPath(table);
            if (string.IsNullOrEmpty(baselinePath)) return;

            var baseline = AssetDatabase.LoadAssetAtPath<ExcelSoSyncBaselineAsset>(baselinePath);
            var workbook = baseline != null ? baseline.ExcelAbsolutePath : null;
            var workbookAvailable = HasLocalWorkbook(workbook);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Excel Sync · 同步来源", EditorStyles.boldLabel);
                if (!string.IsNullOrEmpty(usageNote))
                    EditorGUILayout.HelpBox(usageNote, MessageType.Info);

                if (baseline == null)
                {
                    EditorGUILayout.HelpBox("未找到同步基线。无法从这个资产确定工作簿或查看三方差异。", MessageType.Info);
                    return;
                }

                EditorGUILayout.LabelField("工作簿", workbookAvailable ? Path.GetFileName(workbook) : "不可用");
                EditorGUILayout.LabelField("工作表 / 主键", $"{(string.IsNullOrEmpty(baseline.SheetName) ? "首个工作表" : baseline.SheetName)} / {baseline.PrimaryKeyColumnName}");
                EditorGUILayout.LabelField("行号", $"表头 {baseline.HeaderRowIndex} · 数据从 {baseline.DataStartRowIndex} 开始");
                EditorGUILayout.LabelField("基线快照", $"{baseline.Rows?.Count ?? 0} 行 · {baseline.Headers?.Count ?? 0} 列");
                EditorGUILayout.HelpBox(workbookAvailable
                    ? "基线是上次同步时记录的快照，不表示当前没有差异。"
                    : "基线记录的工作簿不存在或不是本机绝对路径。请先核对来源，不自动改绑到同名文件。",
                    workbookAvailable ? MessageType.Info : MessageType.Warning);

                if (GUILayout.Button("定位同步基线"))
                    EditorGUIUtility.PingObject(baseline);

                using (new EditorGUI.DisabledScope(!workbookAvailable))
                {
                    if (GUILayout.Button("定位 Excel 文件"))
                        EditorUtility.RevealInFinder(workbook);
                    if (GUILayout.Button("查看三方差异（只读）"))
                        ScriptableObjectDataBrowserWindow.OpenComparison(table);
                }

                _showPaths = EditorGUILayout.Foldout(_showPaths, "来源路径", true);
                if (_showPaths)
                {
                    DrawPath("工作簿（基线记录）", workbook);
                    DrawPath("Table Asset", AssetDatabase.GetAssetPath(table));
                    DrawPath("基线资产", baselinePath);
                }
            }
        }

        private static void DrawPath(string label, string path)
        {
            EditorGUILayout.LabelField(label, EditorStyles.miniLabel);
            EditorGUILayout.SelectableLabel(path ?? string.Empty, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
        }

        internal static bool HasLocalWorkbook(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
        }
    }
}

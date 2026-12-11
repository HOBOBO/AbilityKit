using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 按映射展示运行时资源引用；选择和预览只操作临时界面对象，工作簿仍保存资源键。
    /// </summary>
    internal sealed class MobaWorkbookResourceField
    {
        private const string ResourcesFolder = "/Resources/";
        private readonly Type _assetType;
        private string _lookupKey;
        private Object _asset;
        private string _selectionError;

        internal MobaWorkbookResourceField(Type assetType) => _assetType = assetType;

        internal static Type GetAssetType(string presentation) => presentation == "resourcesSprite" ? typeof(Sprite) : null;

        internal static Object Resolve(string key, Type assetType) => string.IsNullOrWhiteSpace(key) || assetType == null
            ? null : Resources.Load(key, assetType);

        internal static bool TryGetKey(Object asset, Type assetType, out string key, out string error)
        {
            key = null;
            if (asset == null || assetType == null || !assetType.IsInstanceOfType(asset) || !EditorUtility.IsPersistent(asset))
            {
                error = "只能选择匹配类型的项目资源。";
                return false;
            }

            var path = AssetDatabase.GetAssetPath(asset);
            var folder = path.LastIndexOf(ResourcesFolder, StringComparison.OrdinalIgnoreCase);
            if (folder < 0)
            {
                error = "该资源不在 Resources 目录下，运行时无法用这个字段加载它。";
                return false;
            }

            var relative = path.Substring(folder + ResourcesFolder.Length);
            var extension = Path.GetExtension(relative);
            var candidate = relative.Substring(0, relative.Length - extension.Length);
            if (Resolve(candidate, assetType) != asset)
            {
                error = "该路径不能加载所选对象。请检查重名资源，或选择可独立加载的 Sprite。";
                return false;
            }

            key = candidate;
            error = null;
            return true;
        }

        internal static void ValidateChange(MobaMappedWorkbook.Field field, string key)
        {
            if (field.Presentation == null || string.IsNullOrEmpty(key)) return;
            var assetType = GetAssetType(field.Presentation);
            if (!TryGetKey(Resolve(key, assetType), assetType, out var canonical, out _) || key != canonical)
                throw new InvalidDataException($"{field.Label}：无法用 Resources 键「{key}」加载所选资源，请重新选择。");
        }

        internal void InvalidateLookup() => _lookupKey = null;

        internal bool IsPreviewLoading => _asset != null && AssetPreview.IsLoadingAssetPreview(_asset.GetInstanceID());

        internal string Draw(GUIContent label, string key, bool editable)
        {
            if (_lookupKey != key)
            {
                _lookupKey = key;
                _asset = Resolve(key, _assetType);
            }

            using (new EditorGUI.DisabledScope(!editable))
            {
                EditorGUI.BeginChangeCheck();
                var next = EditorGUILayout.ObjectField(label, _asset, _assetType, false);
                if (EditorGUI.EndChangeCheck() && next != _asset)
                {
                    _selectionError = null;
                    if (next == null) return string.Empty;
                    if (TryGetKey(next, _assetType, out var nextKey, out _selectionError)) return nextKey;
                }
            }

            if (!string.IsNullOrEmpty(key))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (_asset != null)
                    {
                        var preview = AssetPreview.GetAssetPreview(_asset) ?? AssetPreview.GetMiniThumbnail(_asset);
                        var bounds = GUILayoutUtility.GetRect(52f, 52f, GUILayout.Width(52f));
                        if (preview != null && Event.current.type == EventType.Repaint)
                            GUI.DrawTexture(bounds, preview, ScaleMode.ScaleToFit);
                    }

                    using (new EditorGUILayout.VerticalScope())
                    {
                        EditorGUILayout.SelectableLabel(key, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (_asset != null && GUILayout.Button("定位资源", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                                EditorGUIUtility.PingObject(_asset);
                            if (editable && GUILayout.Button("清除引用", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                            {
                                _selectionError = null;
                                return string.Empty;
                            }
                        }
                    }
                }

                if (_asset == null)
                    EditorGUILayout.HelpBox("未找到资源；原键会保留，直到替换或清除引用。", MessageType.Warning);
            }

            if (!string.IsNullOrEmpty(_selectionError)) EditorGUILayout.HelpBox(_selectionError, MessageType.Warning);
            return key;
        }
    }
}

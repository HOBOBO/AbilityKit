using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Explain.Editor
{
    public sealed class AbilityExplainWindow : EditorWindow
    {
        private AbilityExplainWindowPresenter _presenter;

        [MenuItem("Window/AbilityKit/能力说明")]
        public static void Open()
        {
            var w = GetWindow<AbilityExplainWindow>();
            w.titleContent = new GUIContent("技能解释器");
            w.minSize = new Vector2(1100, 650);
        }

        /// <summary>
        /// 打开解释器并定位指定实体，供领域工作台回跳。
        /// </summary>
        public static void OpenEntity(PipelineItemKey key)
        {
            Open();
            var window = GetWindow<AbilityExplainWindow>();
            window._presenter?.SelectEntity(key);
            window.Focus();
        }

        private void OnEnable()
        {
            var view = new AbilityExplainWindowView(rootVisualElement, () => { if (this != null) Focus(); });
            _presenter = new AbilityExplainWindowPresenter(view);
            view.RestoreReadingView = _presenter.RestoreReadingView;
            view.ShowReturnNotice = message => ShowNotification(new GUIContent(message));
            _presenter.Initialize();
        }

        private void OnDisable()
        {
            _presenter?.Dispose();
            _presenter = null;
        }
    }
}

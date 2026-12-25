using System;
using UnityEngine;
using UnityEngine.UI;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 当前联网对局的往返延迟、预测推进和确认世界对照控件。
    /// </summary>
    internal sealed class BattleNetworkHud : IDisposable
    {
        private readonly BattleContext _battle;
        private readonly RectTransform _root;
        private readonly Text _latency, _prediction, _comparison;
        private readonly Button _predictButton, _compareButton;
        private int _lastMs = -2;

        internal BattleNetworkHud(RectTransform parent, BattleContext battle)
        {
            _battle = battle;
            _root = (RectTransform)new GameObject("NetworkHud", typeof(RectTransform)).transform;
            _root.SetParent(parent, false);
            _root.anchorMin = _root.anchorMax = _root.pivot = Vector2.one;
            _root.anchoredPosition = new Vector2(-14f, -16f);
            _root.sizeDelta = new Vector2(368f, 40f);
            _latency = CreateLabel("RoundTrip", 0, 108, out _);
            _prediction = CreateLabel("Prediction", 112, 112, out var predict);
            _comparison = CreateLabel("ConfirmedWorld", 228, 140, out var compare);
            _predictButton = predict.gameObject.AddComponent<Button>();
            _predictButton.targetGraphic = predict;
            _predictButton.onClick.AddListener(TogglePrediction);
            _compareButton = compare.gameObject.AddComponent<Button>();
            _compareButton.targetGraphic = compare;
            _compareButton.onClick.AddListener(ToggleComparison);
            Refresh();
        }

        private Text CreateLabel(string name, float left, float width, out Image background)
        {
            var panel = new GameObject(name, typeof(RectTransform), typeof(Image));
            background = panel.GetComponent<Image>();
            background.color = new Color(0.08f, 0.11f, 0.14f, 0.9f);
            background.raycastTarget = left > 0;
            var rect = background.rectTransform;
            rect.SetParent(_root, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(left, 0);
            rect.sizeDelta = new Vector2(width, 40);
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 16;
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            return label;
        }

        private void TogglePrediction()
        {
            var session = BattleSessionFeature.ResolveComparisonSession(_battle);
            if (session == null || !session.CanTogglePrediction) return;
            session.SetPredictionRequested(!session.PredictionRequested);
            Refresh();
        }

        private void ToggleComparison()
        {
            var session = BattleSessionFeature.ResolveComparisonSession(_battle);
            if (session == null || !session.CanTogglePrediction) return;
            session.SetComparisonRequested(!session.ComparisonRequested);
            Refresh();
        }

        internal void Refresh()
        {
            var session = BattleSessionFeature.ResolveComparisonSession(_battle);
            var seconds = session?.NetworkRttSeconds;
            var ms = seconds >= 0 && seconds < 3600 ? (int)Math.Round(seconds.Value * 1000) : -1;
            if (_lastMs != ms)
            {
                _lastMs = ms;
                _latency.text = ms < 0 ? "延迟 -- ms" : $"延迟 {ms} ms";
                _latency.color = ms < 0 ? Color.gray : ms < 100 ? new Color(0.5f, 1f, 0.76f) : new Color(1f, 0.78f, 0.4f);
            }
            var supported = session?.CanTogglePrediction == true;
            _predictButton.interactable = _compareButton.interactable = supported;
            _prediction.text = !supported ? "预测 不可用" : !session.PredictionRequested ? "预测 关" :
                session.PredictionActive ? "预测 开" : "预测 等待中";
            _comparison.text = !supported ? "灰色对照 不可用" : !session.ComparisonRequested ? "灰色对照 关" :
                session.TryReadComparison(out _, out _) ? "灰色对照 开" : "灰色对照 等待中";
        }

        /// <summary>
        /// 移除当前对局的按钮监听与节点，保留外部画布。
        /// </summary>
        public void Dispose()
        {
            if (_root == null) return;
            _predictButton.onClick.RemoveListener(TogglePrediction);
            _compareButton.onClick.RemoveListener(ToggleComparison);
            _root.gameObject.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(_root.gameObject);
            else UnityEngine.Object.DestroyImmediate(_root.gameObject);
        }
    }
}

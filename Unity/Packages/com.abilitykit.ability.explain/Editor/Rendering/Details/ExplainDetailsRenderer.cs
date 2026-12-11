using System;
using AbilityKit.Ability.Explain;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Explain.Editor
{
    internal sealed class ExplainDetailsRenderer
    {
        private readonly ScrollView _detailsView;
        private readonly Action<ExplainAction> _onAction;

        public ExplainDetailsRenderer(ScrollView detailsView, Action<ExplainAction> onAction)
        {
            _detailsView = detailsView;
            _onAction = onAction;
        }

        public void Render(ExplainNode node, ExplainDetailsContext context)
        {
            if (_detailsView == null) return;

            _detailsView.Clear();

            var title = new Label(node.Title);
            AbilityExplainStyles.ApplyDetailsTitle(title);
            _detailsView.Add(title);

            VisualElement technical = _detailsView;
            if (!string.IsNullOrEmpty(node.TechnicalDetailsLabel) && (node.SummaryLines?.Count > 0 || node.Source != null))
                technical = new Foldout { text = node.TechnicalDetailsLabel, value = false };

            if (node.SummaryLines != null)
            {
                foreach (var line in node.SummaryLines)
                {
                    var l = new Label(line);
                    AbilityExplainStyles.ApplyDetailsSummary(l);
                    technical.Add(l);
                }
            }

            if (node.Actions != null && node.Actions.Count > 0)
            {
                var actionsRow = new VisualElement { name = "explain-node-actions" };
                AbilityExplainStyles.ApplyActionsRow(actionsRow);

                foreach (var a in node.Actions)
                {
                    var btn = new Button(() => _onAction?.Invoke(a)) { text = a.Name };
                    AbilityExplainStyles.ApplyActionButton(btn);
                    actionsRow.Add(btn);
                }

                _detailsView.Add(actionsRow);
            }

            if (node.Source != null)
            {
                var src = new Label($"Source: {node.Source.Kind} {node.Source.TableName}#{node.Source.RowId} {node.Source.FieldPath}");
                AbilityExplainStyles.ApplyDetailsSource(src);
                technical.Add(src);
            }

            if (technical != _detailsView) _detailsView.Add(technical);

            _detailsView.scrollOffset = UnityEngine.Vector2.zero;

            var providers = AbilityExplainRegistry.GetDetailsSectionProviders(node, context);
            if (providers == null || providers.Count <= 0) return;

            for (var i = 0; i < providers.Count; i++)
            {
                var p = providers[i];
                if (p == null) continue;
                p.Build(_detailsView, node, context);
            }
        }
    }
}

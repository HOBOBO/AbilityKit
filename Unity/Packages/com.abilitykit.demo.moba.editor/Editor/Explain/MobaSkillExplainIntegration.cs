using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Modifiers;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 注册 MOBA 战斗工作台及仅用于构筑对比的冷却修饰预览。
    /// </summary>
    [InitializeOnLoad]
    internal static class MobaSkillExplainIntegration
    {
        static MobaSkillExplainIntegration()
        {
            var workbench = new MobaExplainWorkbench();
            AbilityExplainRegistry.Register((IEntityProvider)workbench);
            AbilityExplainRegistry.Register((IExplainResolver)workbench);
            AbilityExplainRegistry.Register((IExplainEntityListModule)workbench);
            AbilityExplainRegistry.Register((INavigator)workbench);
            AbilityExplainRegistry.Register(new MobaModifierContextEditor());
            AbilityExplainRegistry.Register(new MobaExplainSkillFlowSection());
            AbilityExplainRegistry.Register(new MobaExplainPreviewSection());
            AbilityExplainRegistry.Register(new MobaExplainGameplaySection());
            AbilityExplainRegistry.Register(new MobaExplainSelectionSection());
        }

            private static readonly ModifierCalculator PreviewCalculator = new ModifierCalculator();

            // 预览用一个占位键即可：ModifierCalculator 的浮点计算只按 op 作用到单一 baseValue，Key 仅作元数据。
            private static readonly ModifierKey PreviewKey = ModifierKey.Create(categoryId: 1);

            internal static ExplainNode BuildModifierPreviewNode(SkillDTO skill, List<ModifierPreviewInput> inputs)
            {
                if (inputs == null || inputs.Count == 0) return null;

                var modifiers = new ModifierData[inputs.Count];
                for (var i = 0; i < inputs.Count; i++)
                {
                    modifiers[i] = ToModifierData(inputs[i]);
                }

                // 以技能冷却为演示目标：复用真实 ModifierCalculator，不重算。
                var baseValue = (float)skill.CooldownMs;
                var result = PreviewCalculator.Calculate(modifiers, baseValue);

                var node = ExplainNode.Create("Modifier Preview");
                node.NodeId = $"n_s{skill.Id}/mods";
                node.Kind = "modifier_preview";
                node.SummaryLines.Add($"Cooldown {baseValue:0.#}ms → {result.FinalValue:0.#}ms");
                if (result.HasModifiers)
                {
                    node.SummaryLines.Add(result.ToString());
                }

                for (var i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null) continue;
                    var child = ExplainNode.Create(string.IsNullOrEmpty(input.Label) ? $"{input.Op} {input.Value}" : input.Label);
                    child.NodeId = $"n_s{skill.Id}/mods/{i}";
                    child.Kind = "modifier";
                    child.SummaryLines.Add($"op={input.Op} value={input.Value}");
                    node.Children.Add(child);
                }

                return node;
            }

            private static ModifierData ToModifierData(ModifierPreviewInput input)
            {
                switch (input?.Op)
                {
                    case "mul":
                        return ModifierData.Mul(PreviewKey, input.Value);
                    case "percent_add":
                        return ModifierData.PercentAdd(PreviewKey, input.Value);
                    case "override":
                        return ModifierData.Override(PreviewKey, input.Value);
                    case "add":
                    default:
                        return ModifierData.Add(PreviewKey, input.Value);
                }
            }

        private sealed class MobaModifierContextEditor : IExplainContextEditorProvider
        {
            public int Priority => 0;

            public bool CanEdit(in PipelineItemKey key) => key.Type == "skill";

            public string GetButtonText(in PipelineItemKey key) => "强化/构筑";

            public string GetWindowTitle(in PipelineItemKey key) => "技能修饰预览";

            public VisualElement BuildEditor(ExplainContextEditorContext context)
            {
                var root = new VisualElement();
                root.Add(new Label("选择要预览的修饰（作用到技能冷却）："));

                AddModifierToggle(root, context, "冷却 +500ms", "add", 500f);
                AddModifierToggle(root, context, "冷却 -20%", "percent_add", -0.2f);
                AddModifierToggle(root, context, "冷却 ×0.5", "mul", 0.5f);
                AddModifierToggle(root, context, "冷却固定 1000ms", "override", 1000f);

                return root;
            }

            private static void AddModifierToggle(VisualElement root, ExplainContextEditorContext context, string label, string op, float value)
            {
                var toggle = new Toggle(label) { value = Contains(context.ResolveContext.Modifiers, op, value) };
                toggle.RegisterValueChangedCallback(evt =>
                {
                    var modifiers = context.ResolveContext.Modifiers;
                    if (evt.newValue)
                    {
                        if (modifiers == null)
                        {
                            modifiers = new List<ModifierPreviewInput>();
                            context.ResolveContext.Modifiers = modifiers;
                        }

                        if (!Contains(modifiers, op, value))
                        {
                            modifiers.Add(new ModifierPreviewInput { Op = op, Value = value, Label = label });
                        }
                    }
                    else if (modifiers != null)
                    {
                        modifiers.RemoveAll(m => m != null && m.Op == op && Mathf.Approximately(m.Value, value));
                    }

                    context.RequestResolve();
                });
                root.Add(toggle);
            }

            private static bool Contains(List<ModifierPreviewInput> modifiers, string op, float value)
            {
                if (modifiers == null) return false;
                for (var i = 0; i < modifiers.Count; i++)
                {
                    var m = modifiers[i];
                    if (m != null && m.Op == op && Mathf.Approximately(m.Value, value)) return true;
                }

                return false;
            }
        }
    }
}

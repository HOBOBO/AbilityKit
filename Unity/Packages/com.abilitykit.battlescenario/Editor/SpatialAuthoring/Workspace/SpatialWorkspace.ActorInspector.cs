#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    internal sealed partial class SpatialWorkspace
    {
        private (int Id, string Name)[]? _heroChoices, _attributeChoices;
        private readonly Dictionary<int, IReadOnlyDictionary<int, int>?> _heroSlots = new Dictionary<int, IReadOnlyDictionary<int, int>?>();
        private (string Alias, int HeroId)? _changedHero;

        private void DrawActor(SpatialDraft draft, SpatialDraft.Item item, SpawnActorBlock actor, Action repaint)
        {
            _heroChoices ??= Heroes().Select(hero => (hero.Id, hero.Name)).ToArray();
            DrawConfig("英雄", actor.HeroId, _heroChoices, id =>
            {
                if (!draft.SetActorHero(item, id)) return;
                _changedHero = (item.Key, id);
                repaint();
            });

            _attributeChoices ??= LoadAttributeChoices();
            DrawConfig("属性模板", actor.AttributeTemplateId, _attributeChoices, id =>
            {
                if (draft.SetActorTemplate(item, id)) repaint();
            });
            var team = EditorGUILayout.DelayedIntField("阵营", actor.TeamId);
            if (team >= 0 && team != actor.TeamId && draft.Edit(item, () => actor.TeamId = team)) repaint();

            var hero = Heroes().FirstOrDefault(value => value.Id == actor.HeroId);
            if (hero.UsesBoundTemplate && hero.Attributes > 0 && hero.Attributes != actor.AttributeTemplateId)
                EditorGUILayout.HelpBox($"草稿保留模板 #{actor.AttributeTemplateId}；当前项目的英雄初始化使用英雄绑定模板 #{hero.Attributes}。", MessageType.Info);

            var used = draft.ActorCastSlots(item.Key);
            if (used.Length == 0) return;
            var slots = ResolveSlots(actor.HeroId);
            var missing = slots == null ? Array.Empty<int>() : used.Where(slot => !slots.ContainsKey(slot)).ToArray();
            if (missing.Length > 0)
                EditorGUILayout.HelpBox($"已有输入引用当前英雄未配置的槽位：{string.Join("、", missing)}。请到「输入流程」检查。", MessageType.Warning);
            else if (_changedHero == (item.Key, actor.HeroId))
                EditorGUILayout.HelpBox("保留了已有施法输入；请检查相同槽位在新英雄上是否仍指向预期技能。", MessageType.Info);
        }

        private static void DrawConfig(string label, int id, (int Id, string Name)[] choices, Action<int> set)
        {
            var selected = Array.Find(choices, choice => choice.Id == id);
            EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel);
            using var row = new EditorGUILayout.HorizontalScope();
            using (new EditorGUI.DisabledScope(choices.Length == 0))
            {
                var content = new GUIContent(selected.Name ?? "搜索配置…", selected.Name == null ? $"当前 ID：{id}" : $"{selected.Name}  #{id}");
                var rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight, GUILayout.MinWidth(24));
                if (EditorGUI.DropdownButton(rect, content, FocusType.Keyboard))
                    new SpatialConfigDropdown("选择" + label, choices, set).Show(rect);
            }
            var next = EditorGUILayout.DelayedIntField(id, GUILayout.Width(61));
            if (next != id && next >= 0) set(next);
        }

        private static (int Id, string Name)[] LoadAttributeChoices()
        {
            try { return BattleScenarioEditorIntegration.SpatialAttributeCatalog?.Invoke().Select(choice => (choice.Id, choice.Name)).ToArray() ?? Array.Empty<(int, string)>(); }
            catch (Exception error)
            {
                Debug.LogWarning($"战斗用例无法载入属性模板目录，可手动输入 ID：{error.Message}");
                return Array.Empty<(int, string)>();
            }
        }

        private IReadOnlyDictionary<int, int>? ResolveSlots(int heroId)
        {
            if (_heroSlots.TryGetValue(heroId, out var slots)) return slots;
            try { slots = BattleScenarioEditorIntegration.SpatialHeroSkillSlots?.Invoke(heroId); }
            catch (Exception error) { Debug.LogWarning($"战斗用例无法核对英雄槽位 #{heroId}：{error.Message}"); }
            return _heroSlots[heroId] = slots;
        }
    }
}
#endif

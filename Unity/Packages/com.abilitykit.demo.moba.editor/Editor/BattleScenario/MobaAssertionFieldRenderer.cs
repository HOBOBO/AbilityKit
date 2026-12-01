#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Services;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// MOBA 断言积木的字段渲染器：把框架反射兜底（裸 string/int 输入）替换成下拉框 + 必填提示，
    /// 避免策划/测试手写 trace kind / comparator 拼错。
    /// </summary>
    [InitializeOnLoad]
    public sealed class MobaAssertionFieldRenderer : IContextualBattleBlockFieldRenderer, IBattleBlockCardSummary, IBattleScenarioFocusInspectorFactory
    {
        private static readonly string[] TraceKinds = Enum.GetNames(typeof(MobaExecutionKind))
            .Where(k => k != "None")
            .ToArray();

        private static readonly string[] Comparators = { "eq", "ne", "gt", "gte", "lt", "lte", "contains" };

        private static readonly string[] StateProperties =
            { "hp", "mana", "maxhp", "maxmana", "position", "teamid", "buffcount", "exists" };

        static MobaAssertionFieldRenderer()
        {
            BattleBlockFieldRendererRegistry.Renderer = new MobaAssertionFieldRenderer();
        }

        IBattleScenarioFocusInspector IBattleScenarioFocusInspectorFactory.CreateFocusInspector() => new MobaBattleScenarioFocusInspector();

        public bool TryDrawFields(BattleBlock block)
        {
            return TryDrawFields(block, null);
        }

        public bool TryDrawFields(BattleBlock block, BattleBlockFieldContext context)
        {
            switch (block)
            {
                case MobaCompleteSkillTestBlock b: DrawCompleteSkillTest(b, context?.FocusedSection); return true;
                case DuelSetupBlock b: DrawDuelSetup(b); return true;
                case SpawnActorBlock b: DrawSpawnActor(b); return true;
                case CastSkillBlock b: DrawCastSkill(b, context); return true;
                case MobaSkillOutcomeTestBlock b: DrawSkillOutcome(b, context); return true;
                case MobaSkillDamageTestBlock b: DrawSkillDamage(b, context); return true;
                case AssertTraceBlock b: DrawAssertTrace(b); return true;
                case AssertNoTraceBlock b: DrawAssertNoTrace(b); return true;
                case AssertStateBlock b: DrawAssertState(b, context); return true;
                case AssertContextBlock b: DrawAssertContext(b, context); return true;
                case AssertRelationshipBlock b: DrawAssertRelationship(b); return true;
                default: return false;
            }
        }

        /// <summary>
        /// 面向列表和展开预览输出条件摘要，配置有名称时优先使用名称。
        /// </summary>
        public bool TryDescribe(BattleBlock block, out string caption)
        {
            caption = block switch
            {
                SpawnActorBlock actor => $"{actor.Alias} · {MobaBattleScenarioConfigCatalog.FindHero(actor.HeroId)?.Name ?? $"角色 {actor.HeroId}"} · 阵营 {actor.TeamId}",
                AssertTraceBlock trace => $"应出现：{EventCaption(trace.Kind, trace.ConfigId)} · " +
                    (trace.MaxCount > 0 ? $"{trace.MinCount}–{trace.MaxCount} 次" : $"至少 {trace.MinCount} 次") + EffectScope(trace.UnderEffectId),
                AssertNoTraceBlock absent => $"不得出现：{EventCaption(absent.Kind, absent.ConfigId)}{EffectScope(absent.UnderEffectId)}",
                AssertStateBlock state => $"状态：{state.Alias}.{state.Property} {CompareCaption(state.Comparator)} {state.ExpectedValue}",
                AssertContextBlock context => $"上下文：{context.Alias} · {context.Kind} · {context.Property} {CompareCaption(context.Comparator)} {context.ExpectedValue}",
                AssertRelationshipBlock relation => $"因果：{EventCaption(relation.ParentKind, relation.ParentConfigId)} → {EventCaption(relation.ChildKind, relation.ChildConfigId)}",
                AssertPredictionBlock prediction => $"预测：{prediction.Property} {CompareCaption(prediction.Comparator)} {prediction.ExpectedValue}",
                _ => string.Empty
            };
            return caption.Length > 0;
        }

        internal static string EventCaption(string kind, int configId)
        {
            var label = string.IsNullOrWhiteSpace(kind) ? "未指定事件" : AbilityKit.Game.Editor.BattleDebugDisplayText.TraceKind(kind);
            if (configId <= 0) return label;
            var config = MobaBattleScenarioConfigCatalog.TraceConfigChoices(kind).FirstOrDefault(entry => entry.Id == configId);
            return $"{label} · {config?.Name ?? $"#{configId}"}";
        }

        private static string EffectScope(int id) => id > 0
            ? $" · 限定父效果 {MobaBattleScenarioConfigCatalog.FindEffect(id)?.Name ?? $"#{id}"}" : string.Empty;

        private static string CompareCaption(string value) => value switch
        {
            "eq" => "=", "ne" => "≠", "lt" => "<", "lte" => "≤", "gt" => ">", "gte" => "≥", "contains" => "包含", _ => value
        };

        private static void DrawCompleteSkillTest(MobaCompleteSkillTestBlock b, BattleBlockSection? section)
        {
            if (section == null || section == BattleBlockSection.Setup) DrawRecipeEnvironment(b);
            if (section == null || section == BattleBlockSection.Timeline)
            {
                EditorGUILayout.LabelField("技能输入", EditorStyles.boldLabel);
                DrawRecipeSkill(b);
                b.AtMs = EditorGUILayout.IntField("触发时间（ms）", b.AtMs);
                EditorGUILayout.Space(5f);
            }
            if (section == null || section == BattleBlockSection.Assertion) DrawRecipeAssertions(b);
            if (section == null || section == BattleBlockSection.Setup)
            {
                EditorGUILayout.Space(5f);
                EditorGUILayout.LabelField("执行设置", EditorStyles.boldLabel);
                b.TickRate = EditorGUILayout.IntField("逻辑帧率", b.TickRate);
                b.MaxDurationMs = EditorGUILayout.IntField("最长时长（ms）", b.MaxDurationMs);
                b.SettleDurationMs = EditorGUILayout.IntField("收尾等待（ms）", b.SettleDurationMs);
            }
        }

        private static void DrawRecipeEnvironment(MobaCompleteSkillTestBlock b)
        {
            EditorGUILayout.LabelField("对战配置", EditorStyles.boldLabel);
            b.EnvironmentProfileId = EditorGUILayout.TextField("Environment", b.EnvironmentProfileId);
            b.CasterHeroId = DrawConfigId(
                "Caster Hero",
                b.CasterHeroId,
                MobaBattleScenarioConfigCatalog.Heroes,
                "选择施法者英雄",
                entry =>
                {
                    b.CasterHeroId = entry.Id;
                    if (entry.AttributeTemplateId > 0)
                        b.CasterAttributeTemplateId = entry.AttributeTemplateId;
                });
            b.CasterAttributeTemplateId = DrawConfigId(
                "Caster Attributes",
                b.CasterAttributeTemplateId,
                MobaBattleScenarioConfigCatalog.AttributeTemplates,
                "选择施法者属性模板",
                entry => b.CasterAttributeTemplateId = entry.Id);
            b.TargetHeroId = DrawConfigId(
                "Target Hero",
                b.TargetHeroId,
                MobaBattleScenarioConfigCatalog.Heroes,
                "选择目标英雄",
                entry =>
                {
                    b.TargetHeroId = entry.Id;
                    if (entry.AttributeTemplateId > 0)
                        b.TargetAttributeTemplateId = entry.AttributeTemplateId;
                });
            b.TargetAttributeTemplateId = DrawConfigId(
                "Target Attributes",
                b.TargetAttributeTemplateId,
                MobaBattleScenarioConfigCatalog.AttributeTemplates,
                "选择目标属性模板",
                entry => b.TargetAttributeTemplateId = entry.Id);
            b.TargetDistance = EditorGUILayout.FloatField("Distance", b.TargetDistance);

        }

        private static void DrawRecipeAssertions(MobaCompleteSkillTestBlock b)
        {
            EditorGUILayout.LabelField("预期结果", EditorStyles.boldLabel);
            b.Outcome = (MobaSkillOutcomeKind)EditorGUILayout.EnumPopup("Outcome", b.Outcome);
            if (b.Outcome == MobaSkillOutcomeKind.State)
            {
                b.StateProperty = DrawStringPopup("Property", b.StateProperty, StateProperties);
                b.Comparator = DrawStringPopup("Comparator", b.Comparator, Comparators);
                b.ExpectedValue = DrawRequiredText("Expected Value", b.ExpectedValue);
            }
            else
            {
                b.TraceKind = DrawStringPopup("Trace Kind", b.TraceKind, TraceKinds);
                b.TraceConfigId = DrawTraceConfigId(
                    "ConfigId",
                    b.TraceConfigId,
                    b.TraceKind,
                    b.SkillId,
                    value => b.TraceConfigId = value);
                DrawCompatibilityWarning(
                    MobaBattleScenarioConfigCatalog.FindSkill(b.SkillId),
                    b.TraceKind,
                    b.TraceConfigId);
                if (b.Outcome == MobaSkillOutcomeKind.TraceOccurs)
                    b.MinCount = EditorGUILayout.IntField("MinCount", b.MinCount);
            }

        }

        private static void DrawRecipeSkill(MobaCompleteSkillTestBlock b)
        {
            var entries = MobaBattleScenarioConfigCatalog.SkillChoices(
                b.CasterHeroId,
                b.CasterAttributeTemplateId);
            var selected = entries.FirstOrDefault(entry => entry.Id == b.SkillId);
            var buttonLabel = selected == null ? "选择技能配置" : selected.Label;

            b.SkillId = DrawConfigPicker("技能 ID", b.SkillId, buttonLabel, "选择配方技能", entries, entry =>
            {
                b.SkillId = entry.Id;
                b.Slot = entry.Slot;
                if (b.TraceConfigId <= 0)
                    b.TraceConfigId = MobaBattleScenarioConfigCatalog.PreferredTraceConfigId(b.TraceKind, entry.Id);
            });
            b.Slot = EditorGUILayout.IntField("技能槽位", b.Slot);

            if (b.SkillId > 0 && selected == null)
            {
                EditorGUILayout.HelpBox(
                    $"技能 {b.SkillId} 未在当前英雄/属性模板的 ActiveSkills 中找到；外部 ID 可保留。",
                    MessageType.Warning);
            }
            else if (selected != null && selected.Slot != b.Slot)
            {
                EditorGUILayout.HelpBox(
                    $"技能 {b.SkillId} 配置在槽位 {selected.Slot}，当前填写的是槽位 {b.Slot}。",
                    MessageType.Warning);
            }
        }

        private static void DrawDuelSetup(DuelSetupBlock b)
        {
            b.EnvironmentProfileId = EditorGUILayout.TextField("Environment", b.EnvironmentProfileId);
            b.CasterAlias = EditorGUILayout.TextField("Caster Alias", b.CasterAlias);
            b.CasterHeroId = DrawConfigId(
                "Caster Hero",
                b.CasterHeroId,
                MobaBattleScenarioConfigCatalog.Heroes,
                "选择施法者英雄",
                entry =>
                {
                    b.CasterHeroId = entry.Id;
                    if (entry.AttributeTemplateId > 0)
                        b.CasterAttributeTemplateId = entry.AttributeTemplateId;
                });
            b.CasterAttributeTemplateId = DrawConfigId(
                "Caster Attributes",
                b.CasterAttributeTemplateId,
                MobaBattleScenarioConfigCatalog.AttributeTemplates,
                "选择施法者属性模板",
                entry => b.CasterAttributeTemplateId = entry.Id);

            b.TargetAlias = EditorGUILayout.TextField("Target Alias", b.TargetAlias);
            b.TargetHeroId = DrawConfigId(
                "Target Hero",
                b.TargetHeroId,
                MobaBattleScenarioConfigCatalog.Heroes,
                "选择目标英雄",
                entry =>
                {
                    b.TargetHeroId = entry.Id;
                    if (entry.AttributeTemplateId > 0)
                        b.TargetAttributeTemplateId = entry.AttributeTemplateId;
                });
            b.TargetAttributeTemplateId = DrawConfigId(
                "Target Attributes",
                b.TargetAttributeTemplateId,
                MobaBattleScenarioConfigCatalog.AttributeTemplates,
                "选择目标属性模板",
                entry => b.TargetAttributeTemplateId = entry.Id);
            b.TargetDistance = EditorGUILayout.FloatField("Distance", b.TargetDistance);
        }

        private static void DrawCastSkill(CastSkillBlock b, BattleBlockFieldContext context)
        {
            b.CasterAlias = DrawActorAlias("施法者", b.CasterAlias, context);
            b.TargetAlias = DrawActorAlias("目标", b.TargetAlias, context);
            b.Slot = DrawSkillSlot("技能槽位", b.Slot, b.CasterAlias, context, entry => b.Slot = entry.Slot);
            b.AtMs = EditorGUILayout.IntField("触发时间（ms）", b.AtMs);
        }

        private static void DrawSpawnActor(SpawnActorBlock actor)
        {
            EditorGUILayout.LabelField("身份与阵营", EditorStyles.boldLabel);
            actor.Alias = DrawRequiredText("角色别名", actor.Alias);
            actor.TeamId = EditorGUILayout.IntField("阵营", actor.TeamId);
            actor.HeroId = DrawConfigId("角色配置", actor.HeroId, MobaBattleScenarioConfigCatalog.Heroes, "选择角色配置", entry =>
            {
                actor.HeroId = entry.Id;
                if (entry.AttributeTemplateId > 0) actor.AttributeTemplateId = entry.AttributeTemplateId;
            });
            actor.AttributeTemplateId = DrawConfigId("属性模板", actor.AttributeTemplateId,
                MobaBattleScenarioConfigCatalog.AttributeTemplates, "选择属性模板", entry => actor.AttributeTemplateId = entry.Id);
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("出生设置", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var player = EditorGUILayout.TextField("绑定玩家（可选）", actor.PlayerId ?? string.Empty);
            if (EditorGUI.EndChangeCheck()) actor.PlayerId = player;
            actor.Position = BattleScenarioWindow.DrawOptionalScenarioVector("出生位置", actor.Position);
            if (actor.SkillIds is { Length: > 0 })
                EditorGUILayout.LabelField("技能标记（仅供参考）", string.Join(", ", actor.SkillIds));
        }

        private static void DrawSkillOutcome(MobaSkillOutcomeTestBlock b, BattleBlockFieldContext context)
        {
            b.CasterAlias = DrawActorAlias("施法者", b.CasterAlias, context);
            b.TargetAlias = DrawActorAlias("目标", b.TargetAlias, context);
            b.Slot = DrawSkillSlot(
                "技能槽位",
                b.Slot,
                b.CasterAlias,
                context,
                entry =>
                {
                    b.Slot = entry.Slot;
                    if (b.TraceConfigId <= 0)
                        b.TraceConfigId = MobaBattleScenarioConfigCatalog.PreferredTraceConfigId(b.TraceKind, entry.Id);
                });
            b.AtMs = EditorGUILayout.IntField("AtMs", b.AtMs);
            b.Outcome = (MobaSkillOutcomeKind)EditorGUILayout.EnumPopup("Outcome", b.Outcome);
            if (b.Outcome == MobaSkillOutcomeKind.State)
            {
                b.StateAlias = DrawActorAlias("断言对象", b.StateAlias, context);
                b.StateProperty = DrawStringPopup("Property", b.StateProperty, StateProperties);
                b.Comparator = DrawStringPopup("Comparator", b.Comparator, Comparators);
                b.ExpectedValue = DrawRequiredText("Expected Value", b.ExpectedValue);
                return;
            }

            b.TraceKind = DrawStringPopup("Trace Kind", b.TraceKind, TraceKinds);
            var selectedSkill = ResolveSelectedSkill(b.CasterAlias, b.Slot, context);
            b.TraceConfigId = DrawTraceConfigId(
                "ConfigId",
                b.TraceConfigId,
                b.TraceKind,
                selectedSkill?.Id ?? 0,
                value => b.TraceConfigId = value);
            DrawCompatibilityWarning(selectedSkill, b.TraceKind, b.TraceConfigId);
            if (b.Outcome == MobaSkillOutcomeKind.TraceOccurs)
                b.MinCount = EditorGUILayout.IntField("MinCount", b.MinCount);
        }

        private static void DrawSkillDamage(MobaSkillDamageTestBlock b, BattleBlockFieldContext context)
        {
            b.CasterAlias = DrawActorAlias("施法者", b.CasterAlias, context);
            b.TargetAlias = DrawActorAlias("目标", b.TargetAlias, context);
            b.Slot = DrawSkillSlot(
                "技能槽位",
                b.Slot,
                b.CasterAlias,
                context,
                entry =>
                {
                    b.Slot = entry.Slot;
                    if (b.DamageConfigId <= 0)
                        b.DamageConfigId = MobaBattleScenarioConfigCatalog.PreferredTraceConfigId(
                            "DamageApply",
                            entry.Id);
                });
            b.AtMs = EditorGUILayout.IntField("AtMs", b.AtMs);
            var selectedSkill = ResolveSelectedSkill(b.CasterAlias, b.Slot, context);
            b.DamageConfigId = DrawConfigId(
                "Damage Config",
                b.DamageConfigId,
                selectedSkill == null
                    ? MobaBattleScenarioConfigCatalog.Effects
                    : MobaBattleScenarioConfigCatalog.TraceConfigChoices("DamageApply", selectedSkill.Id),
                "选择伤害/效果配置",
                entry => b.DamageConfigId = entry.Id);
            DrawCompatibilityWarning(selectedSkill, "DamageApply", b.DamageConfigId);
            b.MinCount = EditorGUILayout.IntField("MinCount", b.MinCount);
        }

        private static void DrawAssertTrace(AssertTraceBlock b)
        {
            EditorGUILayout.LabelField("匹配事件", EditorStyles.boldLabel);
            b.Kind = DrawKind(b.Kind, required: true);
            b.ConfigId = DrawTraceConfigId("事件配置（可选）", b.ConfigId, b.Kind, 0, value => b.ConfigId = value);
            b.UnderEffectId = DrawConfigId(
                "父效果范围（可选）",
                b.UnderEffectId,
                MobaBattleScenarioConfigCatalog.Effects,
                "选择父效果配置",
                entry => b.UnderEffectId = entry.Id);
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("通过条件", EditorStyles.boldLabel);
            b.MinCount = EditorGUILayout.IntField("最少命中次数", b.MinCount);
            b.MaxCount = EditorGUILayout.IntField(new GUIContent("最多命中次数", "0 表示不设上限"), b.MaxCount);
            if (b.MaxCount > 0 && b.MaxCount < b.MinCount)
                EditorGUILayout.HelpBox("最大次数小于最小次数，请检查预期范围。", MessageType.Warning);
        }

        private static void DrawAssertNoTrace(AssertNoTraceBlock b)
        {
            EditorGUILayout.LabelField("禁止出现的事件", EditorStyles.boldLabel);
            b.Kind = DrawKind(b.Kind, required: true);
            b.ConfigId = DrawTraceConfigId("ConfigId", b.ConfigId, b.Kind, 0, value => b.ConfigId = value);
            b.UnderEffectId = DrawConfigId(
                "UnderEffectId",
                b.UnderEffectId,
                MobaBattleScenarioConfigCatalog.Effects,
                "选择父效果配置",
                entry => b.UnderEffectId = entry.Id);
        }

        private static void DrawAssertState(AssertStateBlock b, BattleBlockFieldContext context)
        {
            b.Alias = DrawActorAlias("断言对象", b.Alias, context);
            b.Property = DrawStringPopup("检查属性", b.Property, StateProperties);
            b.Comparator = DrawStringPopup("比较方式", b.Comparator, Comparators);
            b.ExpectedValue = EditorGUILayout.TextField("预期值", b.ExpectedValue);
        }

        private static void DrawAssertContext(AssertContextBlock b, BattleBlockFieldContext context)
        {
            b.Alias = DrawActorAlias("断言对象", b.Alias, context);
            b.Kind = DrawKind(b.Kind, required: false);
            b.Property = DrawStringPopup("Property", b.Property, StateProperties);
            b.Comparator = DrawStringPopup("Comparator", b.Comparator, Comparators);
            b.ExpectedValue = EditorGUILayout.TextField("ExpectedValue", b.ExpectedValue);
        }

        private static void DrawAssertRelationship(AssertRelationshipBlock b)
        {
            b.ParentKind = DrawKind(b.ParentKind, required: true);
            b.ParentConfigId = DrawTraceConfigId(
                "ParentConfigId",
                b.ParentConfigId,
                b.ParentKind,
                0,
                value => b.ParentConfigId = value);
            b.ChildKind = DrawKind(b.ChildKind, required: true);
            b.ChildConfigId = DrawTraceConfigId(
                "ChildConfigId",
                b.ChildConfigId,
                b.ChildKind,
                0,
                value => b.ChildConfigId = value);
        }

        private static int DrawTraceConfigId(
            string label,
            int current,
            string traceKind,
            int skillId,
            Action<int> onSelected)
        {
            return DrawConfigId(
                label,
                current,
                MobaBattleScenarioConfigCatalog.TraceConfigChoices(traceKind, skillId),
                "选择事件配置",
                entry => onSelected(entry.Id));
        }

        private static int DrawSkillSlot(
            string label,
            int current,
            string casterAlias,
            BattleBlockFieldContext context,
            Action<MobaBattleScenarioConfigEntry> onSelected)
        {
            ResolveActorConfig(context, casterAlias, out var heroId, out var attributeTemplateId);
            var entries = MobaBattleScenarioConfigCatalog.SkillChoices(heroId, attributeTemplateId);
            var selected = MobaBattleScenarioConfigCatalog.FindSkillChoice(heroId, attributeTemplateId, current);
            var buttonLabel = selected == null ? "选择技能配置" : selected.Label;

            var next = DrawConfigPicker(label, current, buttonLabel, "选择技能", entries, onSelected);
            if ((heroId > 0 || attributeTemplateId > 0) && current > 0 && selected == null)
            {
                EditorGUILayout.HelpBox(
                    $"槽位 {current} 未在当前英雄/属性模板的 ActiveSkills 中找到。",
                    MessageType.Warning);
            }
            return next;
        }

        private static MobaBattleScenarioConfigEntry ResolveSelectedSkill(
            string casterAlias,
            int slot,
            BattleBlockFieldContext context)
        {
            ResolveActorConfig(context, casterAlias, out var heroId, out var attributeTemplateId);
            return MobaBattleScenarioConfigCatalog.FindSkillChoice(heroId, attributeTemplateId, slot);
        }

        private static void DrawCompatibilityWarning(
            MobaBattleScenarioConfigEntry skill,
            string traceKind,
            int configId)
        {
            if (skill == null || configId <= 0 ||
                MobaBattleScenarioConfigCatalog.IsTraceConfigCompatible(traceKind, skill.Id, configId)) return;

            var flowIds = MobaBattleScenarioConfigCatalog.SkillFlowIds(skill.Id);
            var flowText = flowIds.Count == 0 ? "未找到 SkillFlow" : "SkillFlow " + string.Join(", ", flowIds);
            EditorGUILayout.HelpBox(
                $"配置 {configId} 不在技能 {skill.Label} 的 {flowText} 可达范围内；外部或运行时派生 ID 可保留。",
                MessageType.Warning);
        }

        private static int DrawConfigId(
            string label,
            int current,
            IReadOnlyList<MobaBattleScenarioConfigEntry> entries,
            string pickerTitle,
            Action<MobaBattleScenarioConfigEntry> onSelected)
        {
            var selected = entries.FirstOrDefault(entry => entry.Id == current);
            var buttonLabel = selected != null
                ? selected.Label
                : current > 0 ? $"未收录 [{current}]" : "选择配置";

            return DrawConfigPicker(label, current, buttonLabel, pickerTitle, entries, onSelected);
        }

        private static int DrawConfigPicker(string label, int current, string buttonLabel, string pickerTitle,
            IReadOnlyList<MobaBattleScenarioConfigEntry> entries, Action<MobaBattleScenarioConfigEntry> onSelected)
        {
            var stacked = BattleScenarioEditorLayout.StackPicker(BattleScenarioEditorLayout.FieldScope.ContentWidth);
            using var fields = stacked ? new EditorGUILayout.VerticalScope() : null;
            using var inline = stacked ? null : new EditorGUILayout.HorizontalScope();
            var next = EditorGUILayout.IntField(label, current, GUILayout.MinWidth(0f));
            using var pickerRow = stacked ? new EditorGUILayout.HorizontalScope() : null;
            var pickerWidth = stacked ? GUILayout.ExpandWidth(true) : GUILayout.Width(218f);
            if (GUILayout.Button(
                    new GUIContent(buttonLabel, $"{pickerTitle}（可搜索）\n当前：{buttonLabel}"),
                    EditorStyles.popup,
                    pickerWidth, GUILayout.MinWidth(0f)))
            {
                var rect = GUILayoutUtility.GetLastRect();
                new MobaBattleScenarioConfigDropdown(
                    new UnityEditor.IMGUI.Controls.AdvancedDropdownState(),
                    pickerTitle,
                    entries,
                    onSelected).Show(rect);
            }
            DrawRefreshButton();
            return next;
        }

        private static void DrawRefreshButton()
        {
            var content = EditorGUIUtility.IconContent("Refresh");
            content.tooltip = "刷新 MOBA 配置目录";
            if (GUILayout.Button(content, GUILayout.Width(24f), GUILayout.Height(EditorGUIUtility.singleLineHeight)))
                MobaBattleScenarioConfigCatalog.Refresh();
        }

        private static void ResolveActorConfig(
            BattleBlockFieldContext context,
            string alias,
            out int heroId,
            out int attributeTemplateId)
        {
            heroId = 0;
            attributeTemplateId = 0;
            if (context == null || string.IsNullOrWhiteSpace(alias)) return;

            var actor = EnumerateEnvironmentActors(context)
                .FirstOrDefault(spawn => string.Equals(spawn.Alias, alias, StringComparison.Ordinal));
            if (actor == null) return;
            heroId = actor.HeroId;
            attributeTemplateId = actor.AttributeTemplateId;
        }

        private static IEnumerable<SpawnActorBlock> EnumerateEnvironmentActors(BattleBlockFieldContext context) =>
            context == null ? Enumerable.Empty<SpawnActorBlock>() : context.Setup.Concat(context.ExpandedSetup)
                .OfType<SpawnActorBlock>().Where(actor => !string.IsNullOrWhiteSpace(actor.Alias));

        private static string DrawActorAlias(string label, string current, BattleBlockFieldContext context)
        {
            var actors = EnumerateEnvironmentActors(context).GroupBy(actor => actor.Alias, StringComparer.Ordinal)
                .Select(group => group.First()).ToList();
            if (actors.Count == 0) return DrawRequiredText(label, current);
            string next;
            var stacked = BattleScenarioEditorLayout.StackPicker(BattleScenarioEditorLayout.FieldScope.ContentWidth);
            using (stacked ? new EditorGUILayout.VerticalScope() : (IDisposable)new EditorGUILayout.HorizontalScope())
            {
                next = EditorGUILayout.TextField(new GUIContent(label, "可手填运行时生成的角色别名"), current);
                var options = new GUIContent[actors.Count + 1];
                options[0] = new GUIContent("选择环境角色");
                var selected = 0;
                for (var index = 0; index < actors.Count; index++)
                {
                    var actor = actors[index];
                    var hero = MobaBattleScenarioConfigCatalog.FindHero(actor.HeroId);
                    options[index + 1] = new GUIContent(hero == null ? actor.Alias : $"{actor.Alias} · {hero.Name}");
                    if (string.Equals(actor.Alias, next, StringComparison.Ordinal)) selected = index + 1;
                }
                var choice = EditorGUILayout.Popup(selected, options,
                    stacked ? GUILayout.ExpandWidth(true) : GUILayout.Width(218f), GUILayout.MinWidth(0f));
                if (choice > 0 && choice != selected) next = actors[choice - 1].Alias;
            }
            if (string.IsNullOrEmpty(next)) EditorGUILayout.HelpBox(label + " 必填", MessageType.Warning);
            return next;
        }

        /// <summary>trace kind 下拉框；required 时空值标红。</summary>
        private static string DrawKind(string current, bool required)
        {
            var value = DrawStringPopup("事件类型", current, TraceKinds);
            if (required && string.IsNullOrEmpty(value))
                EditorGUILayout.HelpBox("事件类型必填", MessageType.Warning);
            return value;
        }

        private static string DrawRequiredText(string label, string current)
        {
            var value = EditorGUILayout.TextField(label, current);
            if (string.IsNullOrEmpty(value))
                EditorGUILayout.HelpBox(label + " 必填", MessageType.Warning);
            return value;
        }

        private static string DrawStringPopup(string label, string current, string[] options)
        {
            var list = new List<string>(options);
            if (!string.IsNullOrEmpty(current) && !list.Contains(current))
                list.Insert(0, current);
            var index = Math.Max(0, list.IndexOf(current ?? string.Empty));
            index = EditorGUILayout.Popup(label, index, list.ToArray());
            return list[index];
        }
    }
}
#endif

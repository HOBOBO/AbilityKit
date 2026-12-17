#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Predicates;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Game.Editor;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.TriggerAuthoring
{
    public sealed class MobaTriggerAuthoringExtension : ITriggerAuthoringExtension, ITriggerAuthoringExternalReferenceProvider,
        ITriggerAuthoringEventFieldIdProvider
    {
        public const string ExtensionId = "abilitykit.demo.moba";
        public const string BuffSemanticId = "moba.buff-id";
        public const string SkillSemanticId = "moba.skill-id";
        public const string EffectSemanticId = "moba.effect-id";
        public const string ProjectileLauncherSemanticId = "moba.projectile-launcher-id";
        public const string ProjectileSemanticId = "moba.projectile-id";
        public const string AreaSemanticId = "moba.area-id";
        public const string SummonSemanticId = "moba.summon-id";
        public const string SearchQuerySemanticId = "moba.search-query-id";
        public const string ModifierParameterSemanticId = "moba.modifier-parameter-id";
        public const string TagRuleGroupSemanticId = "moba.tag-rule-group-id";
        public const string ActiveGameplayTagSemanticId = "moba.active-gameplay-tag-id";

        public string Id => ExtensionId;

        private static readonly IReadOnlyList<TriggerAuthoringPayloadFieldId> TargetActorFieldIds = Array.AsReadOnly(new[]
        {
            new TriggerAuthoringPayloadFieldId(MobaBattlePayloadFields.TargetActorId, "目标 Actor"),
        });

        internal static IReadOnlyList<TriggerAuthoringPayloadFieldId> BuffRemoveFieldIds => TargetActorFieldIds;

        private static readonly Lazy<MobaEventSubscriptionRegistry> EventTypes =
            new Lazy<MobaEventSubscriptionRegistry>(() => new MobaEventSubscriptionRegistry());

        IReadOnlyList<TriggerAuthoringPayloadFieldId> ITriggerAuthoringEventFieldIdProvider.GetEventFieldIds(
            string eventName, TriggerEventDefinitionData definition)
        {
            if (string.IsNullOrEmpty(eventName) || !EventTypes.Value.TryGetArgsType(eventName, out var type) ||
                type == null || (definition.PayloadType != type.Name && definition.PayloadType != type.FullName))
                return null;
            if (type == typeof(GameplayLifecycleEventArgs) && eventName is GameplayTriggerEvents.Started or
                GameplayTriggerEvents.Tick or GameplayTriggerEvents.TimeExpired or GameplayTriggerEvents.ScoreChanged or GameplayTriggerEvents.Ended)
                return GameplayFieldIds;
            if (type == typeof(DamageResult) && eventName == DamagePipelineEvents.AfterApply)
                return TargetActorFieldIds;
            return null;
        }

        private static readonly IReadOnlyList<TriggerAuthoringPayloadFieldId> GameplayFieldIds = Array.AsReadOnly(new[]
        {
            new TriggerAuthoringPayloadFieldId(GameplayTriggerEvents.FrameIndexField, "帧序号"),
            new TriggerAuthoringPayloadFieldId(GameplayTriggerEvents.WinTeamIdField, "获胜队伍 ID"),
            new TriggerAuthoringPayloadFieldId(GameplayTriggerEvents.TeamIdField, "队伍 ID"),
        });

        IReadOnlyList<TriggerAuthoringExternalReference> ITriggerAuthoringExternalReferenceProvider.FindExternalTriggerReferences(
            int triggerId, TriggerDefinitionData effectiveRule, ICollection<TriggerAuthoringDiagnostic> review)
        {
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(MobaExplainWorkbenchTools.ReadPublishedConfig());
            var locations = index.References(triggerId);
            TriggerPlanJsonDatabase.Record record = default;
            if (locations.Any(location => location.Entry == BattleTriggerAnalysisIndex.EntryKind.PassiveSubscription))
                MobaExplainWorkbenchTools.ReadPublishedTriggerPlans().TryGetRecordByTriggerId(triggerId, out record);
            if (effectiveRule != null && effectiveRule.Id == triggerId)
                ReviewPayloadReads(effectiveRule, locations, record, review);
            var tables = new Dictionary<string, JArray>();
            return locations.Select(location =>
            {
                var (action, note) = ResolveExternalReference(location, triggerId, tables);
                var entry = BattleTriggerAnalysisIndex.DescribeEntry(location.Entry, record);
                return new TriggerAuthoringExternalReference(location.Label, note == null ? entry : entry + "\n" + note, action?.Name,
                    action == null ? (Action)null : () => MobaExplainWorkbenchTools.Navigate(action.NavigateTo));
            }).ToArray();
        }

        internal static void ReviewPayloadReads(TriggerDefinitionData rule, IReadOnlyList<BattleTriggerAnalysisIndex.Location> locations,
            TriggerPlanJsonDatabase.Record record, ICollection<TriggerAuthoringDiagnostic> review)
        {
            var reads = new List<(string Path, TriggerValueRefData Value)>();
            if (rule.Enabled)
            {
                CollectNodeReads(rule.Condition, "条件", reads);
                CollectNodeReads(rule.Actions, "动作", reads);
            }

            var root = $"规则 #{rule.Id}";
            if (reads.Count == 0)
            {
                review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-SCOPE", TriggerAuthoringDiagnosticSeverity.Info, root,
                    "规则当前节点未发现启用的显式载荷读取；不核对表达式、专用节点的隐式读取或子规则。"));
                return;
            }

            review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-SCOPE", TriggerAuthoringDiagnosticSeverity.Info, root,
                $"核对 {reads.Count} 处显式载荷读取。仅核对已索引的入口和静态访问器，不覆盖动态调用、表达式、隐式读取、外部节点组或子规则，也不保证实战取值。"));

            var scopeKnown = TriggerAuthoringRuntimeExporter.TryParseScope(rule.Scope, out var scope);
            var passiveMatches = scopeKnown && scope == (int)TriggerPlanScope.OwnerBound && rule.EntryMode == TriggerEntryMode.Event &&
                record.TriggerId == rule.Id && string.Equals(rule.Event?.Trim(), record.EventName, StringComparison.Ordinal);
            var directMatches = scopeKnown && scope == (int)TriggerPlanScope.Global;
            var groups = locations.GroupBy(location => (location.Entry,
                Payload: (location.Entry == BattleTriggerAnalysisIndex.EntryKind.PassiveSubscription ? passiveMatches : directMatches)
                    ? BattleTriggerAnalysisIndex.ResolvePayloadType(location.Entry, record) : null)).ToArray();

            if (groups.Length == 0 || (rule.EntryMode == TriggerEntryMode.Event &&
                    !groups.Any(group => group.Key.Entry == BattleTriggerAnalysisIndex.EntryKind.PassiveSubscription && group.Key.Payload != null)))
                review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNKNOWN", TriggerAuthoringDiagnosticSeverity.Warning, root,
                    "没有可核对的配置调用方，或草稿的事件订阅不在本批已核对入口内；无法确认该入口的字段。"));

            foreach (var group in groups)
            {
                var payload = group.Key.Payload;
                var caller = group.First().Label;
                var count = group.Count();
                if (count > 1) caller += $" 等 {count} 处";
                var supportsField = ResolveNumericFieldSupport(payload);
                if (supportsField == null)
                {
                    review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNKNOWN", TriggerAuthoringDiagnosticSeverity.Warning, caller,
                        payload == null ? "入口或载荷类型未确认，无法核对字段。" : $"{payload.Name} 的字段访问器未纳入本批核对。"));
                    continue;
                }

                var supported = 0;
                foreach (var (path, value) in reads)
                {
                    var field = value.Path;
                    if (value.Type is not (TriggerValueType.Integer or TriggerValueType.Number or TriggerValueType.Boolean or
                        TriggerValueType.Entity or TriggerValueType.ObjectId) ||
                        (payload == typeof(ProjectileHitArgs) && field.StartsWith("skill_level_", StringComparison.Ordinal)) ||
                        (payload == typeof(SkillPipelineContext) && field.StartsWith("skill.param.", StringComparison.Ordinal)))
                    {
                        review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNKNOWN", TriggerAuthoringDiagnosticSeverity.Warning, path,
                            $"{caller}：字段「{field}」的值类型或配置依赖不在静态核对范围内。"));
                        continue;
                    }

                    var fieldId = SkillRulePayloadFields.FieldId(field);
                    var unavailable = supportsField(fieldId) ? UnavailableAtStage(group.Key.Entry, field)
                        : $"{payload.Name} 的数值访问器不支持该字段。";
                    if (unavailable == null) supported++;
                    else review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNREADABLE", TriggerAuthoringDiagnosticSeverity.Warning, path,
                        $"{caller}：字段「{field}」不可读。{unavailable}"));
                }

                if (supported == reads.Count)
                    review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-SUPPORTED", TriggerAuthoringDiagnosticSeverity.Info, caller,
                        $"{payload.Name} 的访问器静态支持这 {supported} 处读取。"));
            }
        }

        private static Func<int, bool> ResolveNumericFieldSupport(Type payload)
        {
            if (payload == typeof(ProjectileHitArgs)) return MobaBattlePayloadAccessor.SupportsProjectileHitField;
            if (payload == typeof(ProjectileEventArgs)) return MobaBattlePayloadAccessor.SupportsProjectileEventField;
            if (payload == typeof(AreaEventArgs)) return MobaBattlePayloadAccessor.SupportsAreaField;
            if (payload == typeof(DamageResult)) return MobaBattlePayloadAccessor.SupportsDamageResultField;
            if (payload == typeof(SkillPipelineContext)) return SkillPipelineContextPayloadAccessor.SupportsField;
            return null;
        }

        private static string UnavailableAtStage(BattleTriggerAnalysisIndex.EntryKind entry, string field)
        {
            return (entry, field) switch
            {
                (BattleTriggerAnalysisIndex.EntryKind.ProjectileLifecycle, MobaBattlePayloadFields.ProjectileExitReason) =>
                    "退场原因只在投射物退场直调中可读。",
                (BattleTriggerAnalysisIndex.EntryKind.AreaStage, MobaBattlePayloadFields.AreaResidenceMs or MobaBattlePayloadFields.AreaResidenceRatio) =>
                    "区域阶段直调没有停留采样；施法区域结算是另一条调用路径。",
                _ => null
            };
        }

        private static void CollectNodeReads(TriggerNodeData node, string path, ICollection<(string Path, TriggerValueRefData Value)> reads)
        {
            if (node == null || !node.Enabled) return;
            var nodePath = $"{path} / {node.Type}";
            CollectArgumentReads(node.Arguments, nodePath, reads);
            CollectNodeReads(node.Condition, nodePath + " / 分支条件", reads);
            if (node.Children != null)
                for (var index = 0; index < node.Children.Count; index++)
                    CollectNodeReads(node.Children[index], $"{nodePath} / 子节点[{index + 1}]", reads);
            if (node.ElseChildren != null)
                for (var index = 0; index < node.ElseChildren.Count; index++)
                    CollectNodeReads(node.ElseChildren[index], $"{nodePath} / 否则[{index + 1}]", reads);
        }

        private static void CollectArgumentReads(IReadOnlyList<TriggerArgumentData> arguments, string path,
            ICollection<(string Path, TriggerValueRefData Value)> reads)
        {
            if (arguments == null) return;
            foreach (var argument in arguments)
            {
                var value = argument?.Value;
                if (value == null) continue;
                var argumentPath = $"{path} / {argument.Name}";
                if (value.Source == TriggerValueSource.Payload && !string.IsNullOrWhiteSpace(value.Path))
                    reads.Add((argumentPath, value));
                else if (value.Source == TriggerValueSource.Constant && value.Type == TriggerValueType.Object)
                    CollectArgumentReads(value.Fields, argumentPath, reads);
            }
        }

        internal static (ExplainAction Action, string Note) ResolveExternalReference(
            BattleTriggerAnalysisIndex.Location location, int triggerId, Dictionary<string, JArray> tables)
        {
            var directory = location.Table == MobaConfigPaths.SkillFlowsFile
                ? MobaConfigPaths.DefaultResourcesDir : MobaLubanConfigGroups.JsonDirectory;
            var path = MobaExplainPublishedContent.PublishedPath(directory + "/" + location.Table);
            JToken field;
            try
            {
                if (!tables.TryGetValue(path, out var rows))
                    tables[path] = rows = JArray.Parse(File.ReadAllText(MobaExplainPublishedContent.Absolute(path)));
                var matches = rows.OfType<JObject>().Where(row => IsId(row["Id"], location.RowId)).Take(2).ToArray();
                field = matches.Length == 1 ? matches[0].SelectToken(location.FieldPath) : null;
                if (!(field is IJsonLineInfo lineInfo) || !lineInfo.HasLineInfo() ||
                    !(field is JArray values ? values.Any(value => IsId(value, triggerId)) : IsId(field, triggerId)))
                    return (null, "发布 JSON 中没有唯一匹配的行和引用字段，未提供定位。");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is JsonException)
            {
                return (null, "发布 JSON 无法读取，未提供定位：" + error.Message);
            }

            var published = ExplainAction.Navigate("查看发布配置", NavigationTarget.OpenFile(path, ((IJsonLineInfo)field).LineNumber));
            if (!location.AtMs.HasValue) return (published, null);

            var atMs = location.AtMs.Value;
            var point = field.Parent?.Parent as JObject;
            var events = point?.Parent as JArray;
            var phase = events?.Parent?.Parent?.Parent?.Parent as JObject;
            if (!IsId(point?["AtMs"], atMs) || phase?.Value<string>("PhaseId") != location.PhaseId || events == null || events.OfType<JObject>().Count(item =>
                IsId(item["EffectId"], triggerId) && IsId(item["AtMs"], atMs)) != 1)
                return (published, "无法唯一匹配发布打点，仅定位发布配置。");

            try
            {
                var timeline = MobaExplainWorkbenchTools.FindAuthoredTimelinePointAction(location.RowId, location.PhaseId, triggerId, atMs);
                return timeline != null ? (timeline, null) : (published, "未能唯一匹配 ActionEditor 作者打点，仅定位发布配置。");
            }
            catch (Exception error)
            {
                return (published, "无法读取 ActionEditor 作者时间轴，仅定位发布配置：" + error.Message);
            }
        }

        private static bool IsId(JToken token, int value) => token?.Type == JTokenType.Integer && token.Value<long>() == value;

        public void Register(TriggerAuthoringExtensionContext context)
        {
            if (context.AcceptsEvents)
            {
                var scan = TriggerEventCatalogAssemblyScanner.ScanLoadedAssemblies();
                for (var i = 0; i < scan.Events.Count; i++)
                {
                    var definition = scan.Events[i];
                    if (definition?.Description?.IndexOf(
                            "MobaTriggerEventAttribute",
                            StringComparison.Ordinal) >= 0)
                        context.RegisterEvent(definition);
                }
            }
            if (context.AcceptsNodes)
            {
                RegisterConditions(context);
                RegisterActions(context);
            }
            if (context.AcceptsValueSources) RegisterSkillRuntimeValues(context);
            if (context.AcceptsReferenceProviders) RegisterReferenceProviders(context);
        }

        private static void RegisterReferenceProviders(TriggerAuthoringExtensionContext context)
        {
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                BuffSemanticId,
                () => MobaBattleScenarioConfigCatalog.Buffs,
                "buffs"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                SkillSemanticId,
                () => MobaBattleScenarioConfigCatalog.Skills,
                "skills"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                EffectSemanticId,
                () => MobaBattleScenarioConfigCatalog.Effects,
                "effects"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                ProjectileLauncherSemanticId,
                () => MobaBattleScenarioConfigCatalog.ProjectileLaunchers,
                "projectile_launchers"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                ProjectileSemanticId,
                () => MobaBattleScenarioConfigCatalog.Projectiles,
                "projectiles"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                AreaSemanticId,
                () => MobaBattleScenarioConfigCatalog.Aoes,
                "aoes"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                SummonSemanticId,
                () => MobaBattleScenarioConfigCatalog.Summons,
                "summons"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                SearchQuerySemanticId,
                () => MobaBattleScenarioConfigCatalog.SearchQueries,
                "search_query_templates"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                ModifierParameterSemanticId,
                () => MobaBattleScenarioConfigCatalog.TriggerWritableModifierParameters,
                ""));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                TagRuleGroupSemanticId,
                () => MobaBattleScenarioConfigCatalog.TagRuleGroups,
                "tag_rule_groups"));
            context.RegisterReferenceProvider(new MobaConfigReferenceProvider(
                ActiveGameplayTagSemanticId,
                () => MobaBattleScenarioConfigCatalog.ActiveGameplayTags,
                "tag_definitions"));
        }

        private static void RegisterSkillRuntimeValues(TriggerAuthoringExtensionContext context)
        {
            RegisterSkillRuntimeValue(context, "effect", "target_collection", TriggerValueType.Integer, "技能运行时/Effect/目标集合");
            RegisterSkillRuntimeValue(context, "effect", "target_count", TriggerValueType.Number, "技能运行时/Effect/目标数量");
            RegisterSkillRuntimeValue(context, "effect", "e_damage", TriggerValueType.Number, "技能运行时/Effect/周期伤害采样");
            RegisterSkillRuntimeValue(context, "effect", "e_cost", TriggerValueType.Number, "技能运行时/Effect/周期费用采样");
            RegisterSkillRuntimeValue(context, "effect", "e_paid", TriggerValueType.Integer, "技能运行时/Effect/周期付款结果");
            RegisterSkillRuntimeValue(context, "effect", "e_refund", TriggerValueType.Number, "技能运行时/Effect/回复参数采样");
            RegisterSkillRuntimeValue(context, "cast", "wall_rank", TriggerValueType.Number, "技能运行时/Cast/等级采样");
            RegisterSkillRuntimeValue(context, "cast", "rank", TriggerValueType.Number, "Cast rank snapshot for child callbacks");
            RegisterSkillRuntimeValue(context, "effect", "current_target", TriggerValueType.Integer, "技能运行时/Effect/当前遍历目标");
            RegisterSkillRuntimeValue(context, "effect", "claimed", TriggerValueType.Integer, "Source Buff claim result");
            RegisterSkillRuntimeValue(context, "effect", "eligible", TriggerValueType.Integer, "Target settlement eligibility");
            RegisterSkillRuntimeValue(context, "effect", "passive_damage", TriggerValueType.Number, "Claimed effect magnitude sample");
            RegisterSkillRuntimeValue(context, "cast", "residence_ratio", TriggerValueType.Number, "技能运行时/Cast/驻留比例采样");
            RegisterSkillRuntimeValue(context, "cast", "base_magnitude", TriggerValueType.Number, "技能运行时/Cast/基础数值采样");
            RegisterSkillRuntimeValue(context, "cast", "sampled_magnitude", TriggerValueType.Number, "技能运行时/Cast/最终数值采样");
            RegisterSkillRuntimeValue(context, "cast", "phase_complete", TriggerValueType.Number, "技能运行时/Cast/阶段完成标志");
            RegisterSkillRuntimeValue(context, "cast", "showcase_combo", TriggerValueType.Number, "技能运行时/Cast/连击计数");
            RegisterSkillRuntimeValue(context, "effect", "showcase_snapshot_damage", TriggerValueType.Number, "技能运行时/Effect/伤害快照");
            RegisterSkillRuntimeValue(context, "target", "showcase_snapshot_damage", TriggerValueType.Number, "技能运行时/Target/逐目标伤害快照");
            RegisterSkillRuntimeValue(context, "child", "showcase_runtime_id", TriggerValueType.Integer, "技能运行时/Child/生成对象 ID");
            RegisterSkillRuntimeValue(context, "child", "showcase_result_count", TriggerValueType.Integer, "技能运行时/Child/生成数量");
        }

        private static void RegisterSkillRuntimeValue(
            TriggerAuthoringExtensionContext context,
            string scope,
            string key,
            TriggerValueType type,
            string displayName)
        {
            var fullKey = "skill_runtime." + scope + "." + key;
            context.RegisterValueSource(new TriggerAuthoringValueSourceDescriptor(
                "skill_runtime:" + scope + "." + key,
                type,
                displayName,
                "MOBA skill pipeline scoped Blackboard value.",
                fullKey,
                canWrite: true,
                blackboardName: "skill_runtime." + scope,
                blackboardKey: fullKey));
        }

        private static void RegisterConditions(TriggerAuthoringExtensionContext context)
        {
            PositionalConditionCompiler.Register(context, CombatPredicateContracts.Type.HasQueryTarget, "查询存在目标", "Condition/Combat",
                CombatPredicateContracts.Function.HasQueryTarget,
                PositiveIdConditionArgument("query_template_id", SearchQuerySemanticId,
                    "TRG2026", "目标存在查询需要有效的正整数查询模板常量。"));
            HasBuffConditionCompiler.Register(context);
            HealthPercentConditionCompiler.Register(context);
            foreach (var predicate in MobaPlanPredicateFunctions.ParameterlessPredicates)
            {
                context.RegisterCondition(Condition(predicate.NodeType, predicate.DisplayName, "Condition/Context"),
                    new FunctionConditionCompiler(predicate.FunctionKey));
            }
            PayloadActorTypeConditionCompiler.Register(context);
            const string invalidGroupId = "标签规则组 ID 必须是已配置的正整数常量。";
            PositionalConditionCompiler.Register(context, "source_target_tag_rules", "来源与目标标签规则", "Condition/Combat",
                CombatPredicateContracts.Function.SourceTargetTagRules,
                PositiveIdConditionArgument("source_rule_group_id", TagRuleGroupSemanticId, "TRG2025", invalidGroupId, required: false),
                PositiveIdConditionArgument("target_rule_group_id", TagRuleGroupSemanticId, "TRG2025", invalidGroupId, required: false),
                requireAny: ("TRG2024", "来源与目标至少需要一个标签规则组。"));
        }

        private static PositionalConditionArgument PositiveIdConditionArgument(string name, string semanticId,
            string diagnosticCode, string diagnosticMessage, bool required = true) => new(
            new TriggerParameterDescriptor(name, TriggerValueType.Integer, semanticId, required,
                TriggerValueSourceMask.Constant, (diagnosticCode, diagnosticMessage)),
            diagnosticCode, diagnosticMessage, id => id > 0 && id <= int.MaxValue && Math.Truncate(id) == id);

        /// <summary>
        /// 同一份字段描述供编辑器和编译器使用；先读取正式名，再按声明顺序读取别名。
        /// </summary>
        private sealed class ConditionArgument
        {
            private readonly string[] _names;
            internal TriggerParameterDescriptor Descriptor { get; }

            internal ConditionArgument(TriggerParameterDescriptor descriptor, params string[] aliases)
            {
                Descriptor = descriptor;
                _names = new string[aliases.Length + 1];
                _names[0] = descriptor.Name;
                Array.Copy(aliases, 0, _names, 1, aliases.Length);
            }

            internal bool IsPresent(TriggerAuthoringConditionCompilerContext context) => context.HasArgument(_names);

            internal TriggerAuthoringRuntimeValueRefDto Compile(TriggerAuthoringConditionCompilerContext context) =>
                context.CompileArgument(Descriptor.Required, _names);

            /// <summary>
            /// 读取编译期数值；可选字段缺省为零，显式传入非法值时不回退到默认值或低优先级别名。
            /// 由调用方决定如何报告失败，例如多个字段共用一条诊断。
            /// </summary>
            internal bool TryReadConstantNumber(TriggerAuthoringConditionCompilerContext context, out double value,
                Func<double, bool> accepts = null, double defaultValue = 0d)
            {
                if (context.TryGetConstantNumber(out value, _names))
                    return accepts == null || accepts(value);
                if (!Descriptor.Required && !IsPresent(context))
                {
                    value = defaultValue;
                    return true;
                }
                return false;
            }

            internal bool TryReadConstantNumber(TriggerAuthoringConditionCompilerContext context, out double value,
                string diagnosticCode, string diagnosticMessage, Func<double, bool> accepts = null, double defaultValue = 0d)
            {
                if (TryReadConstantNumber(context, out value, accepts, defaultValue)) return true;
                ReportError(context, diagnosticCode, diagnosticMessage);
                return false;
            }

            internal void ReportError(TriggerAuthoringConditionCompilerContext context, string code, string message) =>
                context.ReportError(code, ".arguments." + Descriptor.Name, message);
        }

        /// <summary>
        /// 为固定位置的字段声明编译期数值约束；约束不改变编译后参数的表示。
        /// </summary>
        private readonly struct PositionalConditionArgument
        {
            internal readonly ConditionArgument Field;
            private readonly string _diagnosticCode;
            private readonly string _diagnosticMessage;
            private readonly Func<double, bool> _accepts;

            internal PositionalConditionArgument(TriggerParameterDescriptor descriptor, string diagnosticCode, string diagnosticMessage,
                Func<double, bool> accepts)
            {
                Field = new ConditionArgument(descriptor);
                _diagnosticCode = diagnosticCode;
                _diagnosticMessage = diagnosticMessage;
                _accepts = accepts;
            }

            internal bool TryCompile(TriggerAuthoringConditionCompilerContext context, out TriggerAuthoringRuntimeValueRefDto value)
            {
                value = null;
                if (!Field.Descriptor.Required && !Field.IsPresent(context)) return true;
                if (!Field.TryReadConstantNumber(context, out _, _diagnosticCode, _diagnosticMessage, _accepts)) return false;
                value = Field.Compile(context);
                return value != null;
            }
        }

        /// <summary>
        /// 将一到两个字段按声明顺序编译到既有函数节点；不推断条件语义。
        /// </summary>
        private sealed class PositionalConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            private readonly string _functionKey;
            private readonly PositionalConditionArgument _left;
            private readonly PositionalConditionArgument? _right;
            private readonly (string Code, string Message)? _requireAny;

            private PositionalConditionCompiler(string functionKey, PositionalConditionArgument left, PositionalConditionArgument? right,
                (string Code, string Message)? requireAny)
            {
                _functionKey = functionKey;
                _left = left;
                _right = right;
                _requireAny = requireAny;
            }

            internal static void Register(TriggerAuthoringExtensionContext context, string type, string displayName, string category,
                string functionKey, PositionalConditionArgument left, PositionalConditionArgument? right = null,
                (string Code, string Message)? requireAny = null)
            {
                var fields = right.HasValue ? new[] { left.Field.Descriptor, right.Value.Field.Descriptor } : new[] { left.Field.Descriptor };
                context.RegisterCondition(Condition(type, displayName, category, fields),
                    new PositionalConditionCompiler(functionKey, left, right, requireAny));
            }

            /// <summary>
            /// 参数合法时才输出函数节点；省略的参数沿用导出器的零值占位。
            /// </summary>
            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                if (_requireAny.HasValue && !_left.Field.IsPresent(context) &&
                    (!_right.HasValue || !_right.Value.Field.IsPresent(context)))
                {
                    var (code, message) = _requireAny.Value;
                    context.ReportError(code, ".arguments", message);
                    return;
                }
                if (!_left.TryCompile(context, out var left)) return;
                TriggerAuthoringRuntimeValueRefDto right = null;
                if (_right.HasValue && !_right.Value.TryCompile(context, out right)) return;
                context.EmitFunction(_functionKey, left, right);
            }
        }

        private sealed class FunctionConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            private readonly string _functionKey;

            public FunctionConditionCompiler(string functionKey)
            {
                _functionKey = functionKey;
            }

            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                context.EmitFunction(_functionKey);
            }
        }

        /// <summary>
        /// 按参与者选择分类谓词，并将主类型和可选子类型写入固定参数位。
        /// </summary>
        private sealed class PayloadActorTypeConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            private static readonly ConditionArgument Participant = new(Required("participant", TriggerValueType.Integer));
            private static readonly ConditionArgument MainType = new(Required("main_type", TriggerValueType.Integer));
            private static readonly ConditionArgument UnitSubType = new(Optional("unit_sub_type", TriggerValueType.Integer));

            internal static void Register(TriggerAuthoringExtensionContext context)
            {
                context.RegisterCondition(Condition("payload_actor_type", "事件参与者实体分类", "Condition/Context",
                    Participant.Descriptor, MainType.Descriptor, UnitSubType.Descriptor), new PayloadActorTypeConditionCompiler());
            }

            /// <summary>
            /// 三个字段沿用组级诊断；省略子类型时由导出器在第二个位置补零。
            /// </summary>
            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                if (!Participant.TryReadConstantNumber(context, out var participant, value => value == 0 || value == 1) ||
                    !MainType.TryReadConstantNumber(context, out _, value => IsIntegerInRange(value, 1, 5)) ||
                    !UnitSubType.TryReadConstantNumber(context, out _, value => IsIntegerInRange(value, 1, 7)))
                {
                    context.ReportError("TRG2027", ".arguments", "参与者为 0=Target/1=Source，实体分类和可选单位子类必须为有效枚举常量。");
                    return;
                }
                context.EmitFunction(participant == 1 ? CombatPredicateContracts.Function.PayloadSourceActorType : CombatPredicateContracts.Function.PayloadActorType,
                    MainType.Compile(context), UnitSubType.Compile(context));
            }

            private static bool IsIntegerInRange(double value, int min, int max) =>
                value >= min && value <= max && Math.Truncate(value) == value;
        }

        /// <summary>
        /// 保留 Buff 参数的既有路径与优先级，并按参与者选择运行时谓词。
        /// </summary>
        private sealed class HasBuffConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            private const string OptionsName = "options";
            private const string TargetName = "target";
            private const string CheckStackName = "check_stack";
            private const string TargetModeName = "target_mode";
            private const string ModeName = "mode";

            private static readonly ConditionArgument BuffId = new(Reference("buff_id", BuffSemanticId),
                "buff.id", "buff.buff_id", OptionsName + ".id", OptionsName + ".buff_id");
            private static readonly ConditionArgument CheckStack = new(Optional(CheckStackName, TriggerValueType.Boolean),
                OptionsName + "." + CheckStackName);
            private static readonly ConditionArgument TargetMode = new(TargetChoice(TargetModeName),
                OptionsName + "." + TargetModeName, TargetName + "." + ModeName, TargetName + "." + TargetModeName);

            private static TriggerParameterDescriptor TargetChoice(string name) =>
                Choice(name, false, Option(0, "目标"), Option(1, "来源"));

            internal static void Register(TriggerAuthoringExtensionContext context)
            {
                context.RegisterCondition(Condition(CombatPredicateContracts.Type.HasBuff, "拥有增益效果", "Condition/Combat",
                    BuffId.Descriptor, CheckStack.Descriptor, TargetMode.Descriptor,
                    ObjectParameter(OptionsName, false, CheckStack.Descriptor, TargetMode.Descriptor),
                    ObjectParameter(TargetName, false, TargetChoice(ModeName), TargetMode.Descriptor)),
                    new HasBuffConditionCompiler());
            }

            /// <summary>
            /// 缺省和零选择目标谓词，非零选择来源谓词；参数仍按 Buff ID、叠层检查顺序导出。
            /// </summary>
            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                var buffId = BuffId.Compile(context);
                var checkStack = CheckStack.Compile(context);
                if (!TargetMode.TryReadConstantNumber(context, out var targetMode, "TRG2021",
                        "has_buff 的 target_mode 必须是常量，以便选择运行时谓词。")) return;
                if (buffId != null)
                    context.EmitFunction(targetMode != 0d ? CombatPredicateContracts.Function.HasBuffOwner : CombatPredicateContracts.Function.HasBuff,
                        buffId, checkStack);
            }
        }

        /// <summary>
        /// 将生命百分比条件编译为载荷字段之间的缩放比较，不经运行时谓词函数。
        /// </summary>
        private sealed class HealthPercentConditionCompiler : ITriggerAuthoringConditionCompiler
        {
            private static readonly ConditionArgument Threshold = new(Required("threshold", TriggerValueType.Number));
            private static readonly ConditionArgument CompareType = new(Choice("compare_type", false, Option(0, "小于"), Option(1, "大于")));

            internal static void Register(TriggerAuthoringExtensionContext context)
            {
                context.RegisterCondition(Condition(CombatPredicateContracts.Type.HealthPercent, "生命值百分比", "Condition/Combat",
                    Threshold.Descriptor, CompareType.Descriptor), new HealthPercentConditionCompiler());
            }

            /// <summary>
            /// 将百分数转为载荷最大生命值的倍率；比较方向沿用该条件自身的枚举契约。
            /// </summary>
            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                if (!Threshold.TryReadConstantNumber(context, out var threshold, "TRG2022",
                        "导出 Runtime Plan 时，health_percent 的 threshold 必须是数值常量。")) return;
                if (!CompareType.TryReadConstantNumber(context, out var compareValue, "TRG2023",
                        "health_percent 的 compare_type 必须是常量。")) return;
                if (compareValue != 0d && compareValue != 1d)
                {
                    CompareType.ReportError(context,
                        "TRG2024",
                        "health_percent 的 compare_type 必须为 0（小于）或 1（大于）。");
                    return;
                }

                context.EmitPayloadScaledComparison(
                    "target_hp",
                    "target_max_hp",
                    threshold / 100d,
                    compareValue == 0d ? "LessThan" : "GreaterThan");
            }
        }

        private static void RegisterActions(TriggerAuthoringExtensionContext context)
        {
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate())
                context.RegisterAction(Action(entry.Name, entry.DisplayName, entry.Category,
                    entry.Parameters.Select(parameter => new TriggerParameterDescriptor(parameter.Name,
                        ScalarActionParameterType(parameter.Kind, entry.Name, parameter.Name), parameter.Required)).ToArray()));

            context.RegisterAction(ActionFromSchema(SetHfsmParameterSchema.Instance, "设置角色 HFSM 参数", "Action/Gameplay",
                hiddenOptionalFields: new[] { "toggle", "alternate_value" }));
            context.RegisterAction(Action(
                "query_target_collection",
                "查询目标集合",
                "Action/Targeting",
                WithTargets(Output("result", TriggerValueType.Integer))));
            context.RegisterAction(Action("give_damage", "造成伤害", "Action/Combat", WithTargets(WithMagnitude("damage_amount",
                OneOf("damage_amount", "damage_value", TriggerValueType.Number),
                OneOf("damage_amount", "source_attack_ratio", TriggerValueType.Number),
                OneOf("damage_amount", "damage_value_skill_level_parameter", TriggerValueType.String),
                Optional("damage_value_ref", TriggerValueType.Number),
                Optional("damage_value_ref_skill_level_parameter", TriggerValueType.String),
                Optional("target_missing_hp_ratio_coefficient", TriggerValueType.Number),
                Optional("target_max_hp_ratio_coefficient", TriggerValueType.Number),
                Optional("target_max_hp_ratio_skill_level_parameter", TriggerValueType.String),
                Optional("target_missing_hp_ratio_skill_level_parameter", TriggerValueType.String),
                Optional("target_missing_hp_bonus_min", TriggerValueType.Number),
                Optional("target_missing_hp_bonus_max", TriggerValueType.Number),
                Optional("target_missing_hp_damage_scale_coefficient", TriggerValueType.Number),
                Optional("target_missing_hp_damage_scale_max_bonus", TriggerValueType.Number),
                Optional("projectile_impact_kill_bonus", TriggerValueType.Number),
                Optional("damage_scale", TriggerValueType.Number),
                Optional("damage_scale_skill_level_parameter", TriggerValueType.String),
                Optional("damage_min", TriggerValueType.Number),
                Optional("damage_max", TriggerValueType.Number),
                DamageType("damage_type"),
                DamageReason("reason_kind"),
                Optional("reason_param", TriggerValueType.Integer),
                Choice("attribute_source", false, Option(0, "归属实体"), Option(1, "触发器所有者"))))));
            context.RegisterAction(Action("adjust_damage_number", "调整伤害数值", "Action/Combat", WithMagnitude("damage_modifier",
                OneOf("damage_modifier", "value", TriggerValueType.Number),
                OneOf("damage_modifier", "repeat_target_decay_factor", TriggerValueType.Number),
                OneOf("damage_modifier", "target_missing_hp_ratio_coefficient", TriggerValueType.Number),
                Optional("number_slot", TriggerValueType.Integer),
                Optional("op", TriggerValueType.Integer),
                Optional("source_id", TriggerValueType.Integer),
                DamageReason("reason_kind"),
                Optional("reason_param", TriggerValueType.Integer),
                Optional("require_skill_runtime", TriggerValueType.Boolean),
                Optional("skip_first_hit", TriggerValueType.Boolean),
                Optional("target_hit_count_key_base", TriggerValueType.Integer))));
            context.RegisterAction(ActionFromSchema(SetAttackCriticalSchema.Instance, "Set attack critical", "Action/Combat"));
            context.RegisterAction(ActionFromSchema(TakeDamageSchema.Instance, "承受伤害", "Action/Combat"));
            context.RegisterAction(Action("heal", "治疗", "Action/Combat", WithTargets(WithMagnitude("heal_amount",
                OneOf("heal_amount", "amount", TriggerValueType.Number), DamageType("heal_type"),
                DamageReason("reason_kind"), Optional("reason_param", TriggerValueType.Integer)))));

            context.RegisterAction(Action("add_buff", "添加增益效果", "Action/Buff", WithTargets(
                ReferenceList("buff_ids", BuffSemanticId),
                Optional("duration_ms", TriggerValueType.Integer),
                Optional("duration_skill_level_parameter", TriggerValueType.String))));
            context.RegisterAction(Action("remove_buff", "移除增益效果", "Action/Buff", WithTargets(
                Reference("buff_id", BuffSemanticId, false),
                Optional("source_actor_id", TriggerValueType.Integer),
                Optional("remove_all", TriggerValueType.Boolean),
                Reference("tag_id", ActiveGameplayTagSemanticId, false),
                Optional("reason", TriggerValueType.Integer))));
            context.RegisterAction(Action("execute_trigger", "执行触发器", "Action/Flow",
                Required("trigger_id", TriggerValueType.Integer)));
            context.RegisterAction(Action("add_shield", "添加护盾", "Action/Shield", WithTargets(WithMagnitude("shield_amount",
                Optional("shield_id", TriggerValueType.Integer),
                OneOf("shield_amount", "shield_value", TriggerValueType.Number),
                Optional("absorb_ratio", TriggerValueType.Number),
                Optional("retaliation_skill_level_parameter", TriggerValueType.String),
                Optional("retaliation_magic_ratio", TriggerValueType.Number),
                Optional("priority", TriggerValueType.Integer),
                Optional("damage_type_mask", TriggerValueType.Integer),
                Optional("duration_frames", TriggerValueType.Integer),
                Optional("duration_ms", TriggerValueType.Integer),
                Choice("stacking_policy", false,
                    Option(0, "独立叠加"), Option(1, "合并同护盾与来源"),
                    Option(2, "刷新同护盾与来源"), Option(3, "替换较低优先级"), Option(4, "Merge same shield and original cast")),
                Choice("consume_policy", false,
                    Option(0, "优先级后按最早"), Option(1, "优先级后按最新"),
                    Option(2, "最早优先"), Option(3, "最新优先")),
                OptionalOutput("result", TriggerValueType.Integer),
                OptionalOutput("result_count", TriggerValueType.Integer)))));
            context.RegisterAction(Action("remove_shield", "移除护盾", "Action/Shield", WithTargets(
                OneOf("shield_identity", "shield_id", TriggerValueType.Integer),
                OneOf("shield_identity", "instance_id", TriggerValueType.Integer),
                Optional("source_actor_id", TriggerValueType.Integer),
                Optional("remove_all", TriggerValueType.Boolean))));

            context.RegisterAction(Action("modify_resource", "修改资源", "Action/Resource", WithTargets(
                Required("amount", TriggerValueType.Number), ResourceType("resource_type"),
                Optional("min", TriggerValueType.Number), Optional("max", TriggerValueType.Number))));
            context.RegisterAction(Action("refund_skill_cost_on_kill", "技能击杀返还实际消耗", "Action/Resource",
                Reference("skill_id", SkillSemanticId)));
            context.RegisterAction(Action("consume_resource", "消耗资源", "Action/Resource",
                Optional("amount", TriggerValueType.Number), ResourceType("resource_type")));
            context.RegisterAction(Action("source_buff", "Source-owned target Buff refresh / claim", "Action/Buff", WithTargets(WithMagnitude(null,
                Reference("buff_id", BuffSemanticId), Optional("claim", TriggerValueType.Boolean),
                OptionalOutput("result", TriggerValueType.Integer), OptionalOutput("eligible_result", TriggerValueType.Integer),
                OptionalOutput("magnitude_result", TriggerValueType.Number)))));
            context.RegisterAction(Action("sample_skill_parameter", "采样当前已学技能参数", "Action/Skill",
                Reference("skill_id", SkillSemanticId), Required("parameter", TriggerValueType.String),
                OptionalOutput("result", TriggerValueType.Number)));
            context.RegisterAction(Action("try_consume_resource", "尝试独立周期付款", "Action/Resource",
                Required("amount", TriggerValueType.Number), ResourceType("resource_type"),
                Reference("death_cast_skill_id", SkillSemanticId, false), OptionalOutput("result", TriggerValueType.Integer)));
            context.RegisterAction(Action("convert_resource_to_heal", "将资源转为治疗", "Action/Resource", WithTargets(
                Required("amount", TriggerValueType.Number), ResourceType("resource_type"),
                Optional("heal_ratio", TriggerValueType.Number),
                Optional("out_of_combat_seconds", TriggerValueType.Number),
                DamageType("heal_type"), DamageReason("reason_kind"),
                Optional("reason_param", TriggerValueType.Integer))));

            context.RegisterAction(Action("shoot_projectile", "发射投射物", "Action/Projectile", WithTargets(WithMagnitude(null,
                Reference("launcher_id", ProjectileLauncherSemanticId),
                Reference("projectile_id", ProjectileSemanticId),
                Optional("continuous_process_id", TriggerValueType.Integer),
                Optional("track_target", TriggerValueType.Boolean),
                Optional("use_aim_distance", TriggerValueType.Boolean),
                OptionalOutput("result", TriggerValueType.Integer),
                OptionalOutput("result_count", TriggerValueType.Integer)))));
            context.RegisterAction(Action("remove_projectile", "移除投射物", "Action/Projectile"));
            context.RegisterAction(Action("spawn_summon", "生成召唤物", "Action/Summon",
                Reference("summon_id", SummonSemanticId),
                Optional("duration_skill_level_parameter", TriggerValueType.String),
                Optional("birth_attributes", TriggerValueType.String),
                Optional("position_mode", TriggerValueType.Integer),
                Optional("rotation_mode", TriggerValueType.Integer),
                Optional("interval_ms", TriggerValueType.Number),
                Optional("duration_ms", TriggerValueType.Number),
                Optional("total_count", TriggerValueType.Integer),
                Reference("query_template_id", SearchQuerySemanticId, false),
                Optional("target_mode", TriggerValueType.Integer),
                OptionalOutput("result", TriggerValueType.Integer),
                OptionalOutput("result_count", TriggerValueType.Integer)));
            context.RegisterAction(Action("remove_summon", "移除召唤物", "Action/Summon", WithTargets(
                Reference("summon_id", SummonSemanticId, false),
                Optional("summon_actor_id", TriggerValueType.Integer),
                Optional("root_owner_actor_id", TriggerValueType.Integer),
                Optional("remove_all", TriggerValueType.Boolean),
                Optional("reason", TriggerValueType.Integer))));
            context.RegisterAction(Action("spawn_area", "生成区域", "Action/Area", WithTargets(
                Reference("area_id", AreaSemanticId),
                new TriggerParameterDescriptor("replace_event_area", TriggerValueType.Boolean, false, TriggerValueSourceMask.Constant),
                Optional("forward_yaw_deg", TriggerValueType.Number),
                Optional("capture_cast_frame", TriggerValueType.Boolean),
                Optional("position_mode", TriggerValueType.Integer), Optional("radius", TriggerValueType.Number),
                Optional("duration_frames", TriggerValueType.Integer), Optional("duration_ms", TriggerValueType.Integer),
                Optional("stay_interval_frames", TriggerValueType.Integer),
                Optional("collision_layer_mask", TriggerValueType.Integer),
                Optional("offset_x", TriggerValueType.Number), Optional("offset_y", TriggerValueType.Number),
                Optional("offset_z", TriggerValueType.Number),
                Optional("direction_offset", TriggerValueType.Number),
                Optional("lateral_offset", TriggerValueType.Number),
                Optional("shape_kind", TriggerValueType.Integer),
                Optional("half_angle_deg", TriggerValueType.Number),
                Optional("width", TriggerValueType.Number), Optional("length", TriggerValueType.Number),
                Optional("initial_width", TriggerValueType.Number), Optional("initial_length", TriggerValueType.Number),
                Optional("rectangle_growth_frames", TriggerValueType.Integer),
                Optional("rotation_yaw_deg", TriggerValueType.Number),
                Optional("rotation_frames", TriggerValueType.Integer),
                Optional("initial_radius", TriggerValueType.Number),
                Optional("radius_growth_per_frame", TriggerValueType.Number),
                Optional("anchor_at_origin", TriggerValueType.Boolean),
                Optional("area_group_key", TriggerValueType.Integer),
                Optional("claim_targets_within_group", TriggerValueType.Boolean),
                Optional("claim_unit_sub_type_mask", TriggerValueType.Integer),
                OptionalOutput("result", TriggerValueType.Integer),
                OptionalOutput("result_count", TriggerValueType.Integer))));
            context.RegisterAction(Action("spawn_area_batch", "批量生成区域", "Action/Area", WithTargets(
                Reference("area_id", AreaSemanticId),
                Optional("position_mode", TriggerValueType.Integer), Optional("radius", TriggerValueType.Number),
                Optional("duration_frames", TriggerValueType.Integer), Optional("duration_ms", TriggerValueType.Integer),
                Optional("stay_interval_frames", TriggerValueType.Integer),
                Optional("collision_layer_mask", TriggerValueType.Integer),
                Optional("offset_x", TriggerValueType.Number), Optional("offset_y", TriggerValueType.Number),
                Optional("offset_z", TriggerValueType.Number),
                Optional("direction_offset", TriggerValueType.Number),
                Optional("lateral_offset", TriggerValueType.Number),
                Optional("shape_kind", TriggerValueType.Integer),
                Optional("width", TriggerValueType.Number), Optional("length", TriggerValueType.Number),
                Optional("initial_radius", TriggerValueType.Number),
                Optional("radius_growth_per_frame", TriggerValueType.Number),
                Optional("anchor_at_origin", TriggerValueType.Boolean),
                Optional("area_group_key", TriggerValueType.Integer),
                Optional("claim_targets_within_group", TriggerValueType.Boolean),
                Optional("claim_unit_sub_type_mask", TriggerValueType.Integer),
                Optional("pattern_kind", TriggerValueType.Integer),
                Required("pattern_count", TriggerValueType.Integer),
                Required("pattern_apothem", TriggerValueType.Number),
                Optional("pattern_start_angle_deg", TriggerValueType.Number),
                Optional("pattern_angle_step_deg", TriggerValueType.Number),
                Required("pattern_edge_width", TriggerValueType.Number),
                Optional("pattern_edge_length", TriggerValueType.Number),
                OptionalOutput("result", TriggerValueType.Integer),
                OptionalOutput("result_count", TriggerValueType.Integer))));
            context.RegisterAction(Action("spawn_area_pattern", "按布局生成区域组", "Action/Area", WithTargets(
                Reference("area_id", AreaSemanticId),
                Optional("position_mode", TriggerValueType.Integer), Optional("radius", TriggerValueType.Number),
                Optional("duration_frames", TriggerValueType.Integer), Optional("duration_ms", TriggerValueType.Integer),
                Optional("stay_interval_frames", TriggerValueType.Integer),
                Optional("collision_layer_mask", TriggerValueType.Integer),
                Optional("offset_x", TriggerValueType.Number), Optional("offset_y", TriggerValueType.Number),
                Optional("offset_z", TriggerValueType.Number),
                Optional("direction_offset", TriggerValueType.Number),
                Optional("lateral_offset", TriggerValueType.Number),
                Optional("shape_kind", TriggerValueType.Integer),
                Optional("width", TriggerValueType.Number), Optional("length", TriggerValueType.Number),
                Optional("initial_radius", TriggerValueType.Number),
                Optional("radius_growth_per_frame", TriggerValueType.Number),
                Optional("anchor_at_origin", TriggerValueType.Boolean),
                Optional("area_group_key", TriggerValueType.Integer),
                Optional("claim_targets_within_group", TriggerValueType.Boolean),
                Optional("claim_unit_sub_type_mask", TriggerValueType.Integer),
                Required("pattern_kind", TriggerValueType.Integer),
                Required("pattern_count", TriggerValueType.Integer),
                Required("pattern_apothem", TriggerValueType.Number),
                Optional("pattern_start_angle_deg", TriggerValueType.Number),
                Optional("pattern_angle_step_deg", TriggerValueType.Number),
                Optional("pattern_edge_width", TriggerValueType.Number),
                Optional("pattern_edge_length", TriggerValueType.Number),
                OptionalOutput("result", TriggerValueType.Integer),
                OptionalOutput("result_count", TriggerValueType.Integer))));
            context.RegisterAction(Action("remove_area", "移除区域", "Action/Area", WithTargets(
                OneOf("area_identity", "area_id", TriggerValueType.Integer),
                Reference("template_id", AreaSemanticId, false, "area_identity"),
                OneOf("area_identity", "owner_actor_id", TriggerValueType.Integer),
                Optional("remove_all", TriggerValueType.Boolean))));
            context.RegisterAction(Action("start_auxiliary_skill", "启动辅助技能", "Action/Skill",
                Reference("skill_id", SkillSemanticId)));
            context.RegisterAction(Action("cancel_skill", "取消技能", "Action/Skill", WithTargets(
                Choice("mode", false, Option(0, "自动"), Option(1, "全部"),
                    Option(2, "技能槽位"), Option(3, "技能 ID")),
                Reference("skill_id", SkillSemanticId, false), Optional("skill_slot", TriggerValueType.Integer),
                Optional("remove_all", TriggerValueType.Boolean))));
            context.RegisterAction(Action("start_cooldown", "开始冷却", "Action/Skill",
                Reference("skill_id", SkillSemanticId, false), Optional("skill_slot", TriggerValueType.Integer),
                Required("cooldown_ms", TriggerValueType.Integer)));
            context.RegisterAction(Action("reset_cooldown", "重置冷却", "Action/Skill", WithTargets(
                Reference("skill_id", SkillSemanticId, false, "skill_identity"),
                OneOf("skill_identity", "skill_slot", TriggerValueType.Integer),
                Optional("reduction_ms", TriggerValueType.Integer), Optional("reduction_ratio", TriggerValueType.Number))));
            context.RegisterAction(Action("add_skill_param_modifier", "添加技能参数修饰", "Action/Skill", WithTargets(
                Reference("parameter_id", ModifierParameterSemanticId),
                Choice("operation", false,
                    Option(0, "加法"), Option(1, "乘法"), Option(2, "覆盖"), Option(3, "百分比加成")),
                Required("value", TriggerValueType.Number),
                Required("source_id", TriggerValueType.Integer),
                Optional("priority", TriggerValueType.Integer))));
            context.RegisterAction(Action("remove_skill_param_modifiers", "移除技能参数修饰", "Action/Skill", WithTargets(
                Required("source_id", TriggerValueType.Integer))));

            context.RegisterAction(Action("dash", "冲刺", "Action/Motion", WithContinuous(
                Optional("speed", TriggerValueType.Number), Optional("duration_ms", TriggerValueType.Number),
                Optional("direction_mode", TriggerValueType.Integer), Optional("priority", TriggerValueType.Integer),
                Optional("apply_to_caster", TriggerValueType.Boolean),
                Optional("hit_trigger_plan_id", TriggerValueType.Integer),
                Optional("collision_selection", TriggerValueType.Integer),
                Optional("stop_on_collision", TriggerValueType.Boolean),
                Optional("motion_group_id", TriggerValueType.Integer),
                Optional("move_to_aim_position", TriggerValueType.Boolean),
                Optional("pass_through_walls", TriggerValueType.Boolean))));
            context.RegisterAction(Action("resolve_cast_area", "结算施法区域", "Action/Skill",
                Required("terminal_trigger_id", TriggerValueType.Integer), Optional("maturation_ms", TriggerValueType.Integer), Optional("pending_only", TriggerValueType.Boolean), Optional("owned_area", TriggerValueType.Boolean)));
            context.RegisterAction(Action("consume_buff_qualification", "消费来源强化资格", "Action/Skill",
                Required("hit_trigger_id", TriggerValueType.Integer)));
            context.RegisterAction(Action("jump", "跳跃", "Action/Motion", WithContinuous(
                Optional("height", TriggerValueType.Number), Optional("duration_ms", TriggerValueType.Number),
                Optional("priority", TriggerValueType.Integer), Optional("apply_to_caster", TriggerValueType.Boolean),
                Optional("motion_group_id", TriggerValueType.Integer),
                Optional("landing_trigger_ids", TriggerValueType.IntegerList))));
            context.RegisterAction(Action("pull", "拉拽", "Action/Motion", WithTargets(WithContinuous(
                Optional("speed", TriggerValueType.Number), Optional("duration_ms", TriggerValueType.Number),
                Optional("origin_source", TriggerValueType.Integer),
                Optional("direction_mode", TriggerValueType.Integer), Optional("target_distance", TriggerValueType.Number),
                Optional("distance_scale_reference", TriggerValueType.Number), Optional("distance_scale_near", TriggerValueType.Number),
                Optional("distance_scale_far", TriggerValueType.Number),
                Optional("priority", TriggerValueType.Integer), Optional("motion_group_id", TriggerValueType.Integer)))));

            context.RegisterAction(Action("play_presentation", "播放表现", "Action/Presentation",
                Required("template_id", TriggerValueType.Integer), Optional("target_mode", TriggerValueType.Integer),
                Optional("duration_ms", TriggerValueType.Integer), Optional("stop", TriggerValueType.Boolean),
                Optional("x", TriggerValueType.Number), Optional("y", TriggerValueType.Number),
                Optional("z", TriggerValueType.Number), Optional("scale", TriggerValueType.Number),
                Optional("radius", TriggerValueType.Number)));
            context.RegisterAction(ActionFromSchema(EmitSchema.Instance, "发送表现事件", "Action/Presentation"));
            context.RegisterAction(ActionFromSchema(SetGameplayVarSchema.Instance, "设置玩法变量", "Action/Gameplay",
                payloadFieldIdFields: new[] { "scope_payload_field_id" }));
            context.RegisterAction(ActionFromSchema(AwardTeamKillScoreSchema.Instance, "英雄击杀计分", "Action/Gameplay"));
            context.RegisterAction(ActionFromSchema(AdvanceGameplayCounterSchema.Instance, "推进玩法计数器", "Action/Gameplay",
                displayAfter: "hfsm_parameter_id", displayFields: new[] { "hfsm_value_scale", "hfsm_value_offset" }));
            context.RegisterAction(Action("adjust_damage_from_gameplay_counter", "Set attack critical", "Action/Gameplay",
                Required("key_id", TriggerValueType.Integer),
                Required("scope_payload_field_id", TriggerValueType.Integer),
                Required("threshold", TriggerValueType.Number),
                Optional("value", TriggerValueType.Number), Optional("source_id", TriggerValueType.Integer),
                Optional("reason_kind", TriggerValueType.Integer), Optional("reason_param", TriggerValueType.Integer),
                Optional("number_slot", TriggerValueType.Integer), Optional("op", TriggerValueType.Integer)));
            context.RegisterAction(Action("consume_gameplay_counter", "Consume gameplay counter", "Action/Gameplay",
                Required("key_id", TriggerValueType.Integer),
                Required("scope_payload_field_id", TriggerValueType.Integer),
                Required("threshold", TriggerValueType.Number),
                Optional("reset_value", TriggerValueType.Number),
                Optional("reason_kind", TriggerValueType.Integer),
                Optional("reason_param", TriggerValueType.Integer),
                Optional("trigger_id", TriggerValueType.Integer),
                Optional("per_skill_cast", TriggerValueType.Boolean)));
            context.RegisterAction(ActionFromSchema(EndGameSchema.Instance, "结束游戏", "Action/Gameplay"));
            context.RegisterAction(Action("damage_structure_from_minion", "Damage structure from minion", "Action/Gameplay"));
        }
        private static TriggerTypeDescriptor Condition(
            string type, string displayName, string category, params TriggerParameterDescriptor[] parameters)
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Condition, type, displayName, category, 0, 0, parameters);
        }

        private static TriggerTypeDescriptor Action(
            string type, string displayName, string category, params TriggerParameterDescriptor[] parameters)
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Action, type, displayName, category, 0, 0, true, parameters);
        }

        /// <summary>
        /// 为具有生成 Schema 的简单标量动作读取作者化参数。与生成器共用 Args 上的声明，
        /// 以第一个非空别名作为编辑器参数名。范围、默认值和兼容别名仍由运行时 Schema 处理。
        /// 可不展示明确指定的可选字段，并将指定的可见字段移到锚点之后；不改变运行时参数契约。
        /// </summary>
        internal static TriggerTypeDescriptor ActionFromSchema<TArgs>(
            MobaPlanActionSchemaBase<TArgs> schema, string displayName, string category,
            string displayAfter = null, string[] displayFields = null, string[] hiddenOptionalFields = null,
            string[] payloadFieldIdFields = null)
        {
            var argsType = schema.ArgsType;
            var constructors = argsType.GetConstructors();
            if (argsType.GetCustomAttribute<GenerateMobaPlanActionSchemaAttribute>() == null || constructors.Length != 1)
                throw new InvalidOperationException($"Action '{schema.ConfigActionName}' needs annotated Args with a single public constructor.");

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parameters = constructors[0].GetParameters();
            var hidden = new HashSet<string>(StringComparer.Ordinal);
            var payloadFieldIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in payloadFieldIdFields ?? Array.Empty<string>())
                if (string.IsNullOrWhiteSpace(field) || !payloadFieldIds.Add(field))
                    throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has an empty or duplicate payload field ID parameter '{field}'.");
            foreach (var field in hiddenOptionalFields ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(field) || !hidden.Add(field))
                    throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has an empty or duplicate hidden field '{field}'.");
            }

            var descriptors = new List<TriggerParameterDescriptor>(parameters.Length);
            foreach (var parameter in parameters)
            {
                var arg = parameter.GetCustomAttribute<MobaPlanActionArgAttribute>();
                var name = arg?.Aliases.FirstOrDefault(alias => !string.IsNullOrWhiteSpace(alias));
                if (name == null || !names.Add(name))
                    throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has a missing or duplicate authoring name for '{parameter.Name}'.");

                if (hidden.Remove(name))
                {
                    if (arg.Required)
                        throw new InvalidOperationException($"Action '{schema.ConfigActionName}' cannot hide required field '{name}'.");
                    continue;
                }

                var type = ScalarActionParameterType(arg.Kind, schema.ConfigActionName, name);
                if (payloadFieldIds.Remove(name))
                {
                    if (type != TriggerValueType.Integer)
                        throw new InvalidOperationException($"Action '{schema.ConfigActionName}' needs integer storage for payload field ID '{name}'.");
                    descriptors.Add(new TriggerParameterDescriptor(name, type, TriggerAuthoringPayloadFieldId.SemanticId,
                        arg.Required, semanticPolicy: TriggerParameterSemanticPolicy.None));
                }
                else descriptors.Add(new TriggerParameterDescriptor(name, type, arg.Required));
            }
            if (hidden.Count > 0)
                throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has unknown hidden fields: {string.Join(", ", hidden.OrderBy(field => field, StringComparer.Ordinal))}.");
            if (payloadFieldIds.Count > 0)
                throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has unknown or hidden payload field ID parameters: {string.Join(", ", payloadFieldIds.OrderBy(field => field, StringComparer.Ordinal))}.");

            if (displayAfter == null && (displayFields == null || displayFields.Length == 0))
                return Action(schema.ConfigActionName, displayName, category, descriptors.ToArray());

            if (string.IsNullOrWhiteSpace(displayAfter) || displayFields == null || displayFields.Length == 0)
                throw new InvalidOperationException($"Action '{schema.ConfigActionName}' needs a display anchor and fields to move together.");

            var moved = new TriggerParameterDescriptor[displayFields.Length];
            for (var index = 0; index < displayFields.Length; index++)
            {
                var name = displayFields[index];
                var position = descriptors.FindIndex(parameter => parameter.Name == name);
                if (position < 0 || name == displayAfter)
                    throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has an unknown, duplicate or anchored display field '{name}'.");

                moved[index] = descriptors[position];
                descriptors.RemoveAt(position);
            }

            var anchor = descriptors.FindIndex(parameter => parameter.Name == displayAfter);
            if (anchor < 0)
                throw new InvalidOperationException($"Action '{schema.ConfigActionName}' has an unknown display anchor '{displayAfter}'.");

            descriptors.InsertRange(anchor + 1, moved);
            return Action(schema.ConfigActionName, displayName, category, descriptors.ToArray());
        }

        private static TriggerValueType ScalarActionParameterType(MobaPlanActionArgKind kind, string actionName, string parameterName) => kind switch
        {
            MobaPlanActionArgKind.Int => TriggerValueType.Integer,
            MobaPlanActionArgKind.Float => TriggerValueType.Number,
            MobaPlanActionArgKind.Bool or MobaPlanActionArgKind.BoolNonZero => TriggerValueType.Boolean,
            _ => throw new InvalidOperationException($"Action '{actionName}' needs an explicit authoring descriptor for '{parameterName}' ({kind})."),
        };

        private static TriggerParameterDescriptor Required(string name, TriggerValueType type)
        {
            return new TriggerParameterDescriptor(name, type);
        }

        private static TriggerParameterDescriptor Optional(string name, TriggerValueType type)
        {
            return new TriggerParameterDescriptor(name, type, false);
        }

        private static TriggerParameterDescriptor Reference(
            string name,
            string semanticId,
            bool required = true,
            string requiredGroup = null)
        {
            return new TriggerParameterDescriptor(
                name,
                TriggerValueType.Integer,
                semanticId,
                required,
                TriggerValueSourceMask.All,
                TriggerParameterAccess.Read,
                requiredGroup);
        }

        private static TriggerParameterDescriptor ReferenceList(
            string name,
            string semanticId,
            bool required = true)
        {
            return new TriggerParameterDescriptor(
                name,
                TriggerValueType.IntegerList,
                semanticId,
                required);
        }

        private static TriggerParameterDescriptor Output(string name, TriggerValueType type)
        {
            const TriggerValueSourceMask variables =
                TriggerValueSourceMask.Context |
                TriggerValueSourceMask.LocalBlackboard |
                TriggerValueSourceMask.GlobalBlackboard;
            return new TriggerParameterDescriptor(
                name,
                type,
                true,
                variables,
                TriggerParameterAccess.Output);
        }

        private static TriggerParameterDescriptor OptionalOutput(string name, TriggerValueType type)
        {
            const TriggerValueSourceMask variables =
                TriggerValueSourceMask.Context |
                TriggerValueSourceMask.LocalBlackboard |
                TriggerValueSourceMask.GlobalBlackboard;
            return new TriggerParameterDescriptor(
                name,
                type,
                false,
                variables,
                TriggerParameterAccess.Output);
        }

        private static TriggerParameterDescriptor OneOf(string group, string name, TriggerValueType type)
        {
            return new TriggerParameterDescriptor(
                name, type, false, TriggerValueSourceMask.All, TriggerParameterAccess.Read, group);
        }

        private static TriggerParameterDescriptor ObjectParameter(
            string name, bool required, params TriggerParameterDescriptor[] fields)
        {
            return new TriggerParameterDescriptor(
                name, TriggerValueType.Object, required, TriggerValueSourceMask.All,
                TriggerParameterAccess.Read, null, fields);
        }

        private static TriggerParameterDescriptor Choice(
            string name, bool required, params TriggerParameterOption[] options)
        {
            return new TriggerParameterDescriptor(
                name, TriggerValueType.Integer, required, TriggerValueSourceMask.All,
                TriggerParameterAccess.Read, null, options);
        }

        private static TriggerParameterOption Option(long value, string displayName)
        {
            return new TriggerParameterOption(value, displayName);
        }

        private static TriggerParameterDescriptor DamageType(string name)
        {
            return Choice(name, false,
                Option(0, "无"), Option(1, "物理"), Option(2, "魔法"), Option(4, "真实"));
        }

        private static TriggerParameterDescriptor DamageReason(string name)
        {
            return Choice(name, false,
                Option(0, "无"), Option(1, "技能"), Option(2, "普通攻击"),
                Option(3, "增益效果"), Option(4, "道具"), Option(5, "环境"));
        }

        private static TriggerParameterDescriptor ResourceType(string name)
        {
            return Choice(name, false,
                Option(0, "无"), Option(1, "生命值"), Option(2, "法力"), Option(3, "怒气"),
                Option(4, "能量"), Option(5, "弹药"), Option(6, "连击点"));
        }

        private static TriggerParameterDescriptor[] WithTargets(params TriggerParameterDescriptor[] parameters)
        {
            return Append(parameters, new[]
            {
                ObjectParameter("target", false,
                    Reference("query_template_id", SearchQuerySemanticId, false),
                    Optional("actor_id", TriggerValueType.Integer),
                    Optional("payload_field_id", TriggerValueType.Integer),
                    Choice("source", false,
                        Option(3, "上下文目标"), Option(4, "自身"), Option(2, "指定实体"),
                        Option(1, "全部实体"), Option(5, "同队实体"), Option(6, "敌方实体"),
                        Option(7, "主类型"), Option(8, "单位子类型"),
                        Option(9, "自己的活体召唤物（参数：召唤模板 ID）"), Option(1000, "查询模板")),
                    Optional("source_param", TriggerValueType.Integer),
                    Choice("filter", false,
                        Option(0, "无"), Option(0x0204, "要求有效 ID"), Option(0x0205, "要求位置信息"),
                        Option(0x0101, "圆形范围"), Option(0x0102, "扇形范围"),
                        Option(0x0301, "排除施法者"), Option(0x0302, "排除上下文目标"),
                        Option(0x0201, "白名单"), Option(0x0202, "黑名单")),
                    Optional("filter_param", TriggerValueType.Integer), Optional("radius", TriggerValueType.Number),
                    Optional("half_angle_deg", TriggerValueType.Number),
                    Choice("order", false,
                        Option(0, "无"), Option(0x2001, "固定为零"), Option(0x2002, "随机"),
                        Option(0x2004, "距施法者距离"), Option(0x2005, "距上下文目标距离")),
                    Optional("order_param", TriggerValueType.Integer),
                    Choice("select", false, Option(0x1001, "前 K 个"), Option(0x1002, "流式选择前 K 个")),
                    Optional("max_count", TriggerValueType.Integer), Optional("self", TriggerValueType.Boolean)),
                Reference("query_template_id", SearchQuerySemanticId, false),
                Optional("target_actor_id", TriggerValueType.Integer),
                Optional("target_payload_field_id", TriggerValueType.Integer),
                Choice("target_source", false,
                    Option(3, "上下文目标"), Option(4, "自身"), Option(2, "指定实体"),
                    Option(1, "全部实体"), Option(5, "同队实体"), Option(6, "敌方实体"),
                    Option(7, "主类型"), Option(8, "单位子类型"),
                    Option(9, "自己的活体召唤物（参数：召唤模板 ID）"), Option(1000, "查询模板")),
                Optional("target_source_param", TriggerValueType.Integer),
                Choice("target_filter", false,
                    Option(0, "无"), Option(0x0204, "要求有效 ID"), Option(0x0205, "要求位置信息"),
                    Option(0x0101, "圆形范围"), Option(0x0102, "扇形范围"),
                    Option(0x0301, "排除施法者"), Option(0x0302, "排除上下文目标"),
                    Option(0x0201, "白名单"), Option(0x0202, "黑名单")),
                Optional("target_filter_param", TriggerValueType.Integer),
                Optional("target_radius", TriggerValueType.Number),
                Optional("target_half_angle_deg", TriggerValueType.Number),
                Choice("target_order", false,
                    Option(0, "无"), Option(0x2001, "固定为零"), Option(0x2002, "随机"),
                    Option(0x2004, "距施法者距离"), Option(0x2005, "距上下文目标距离")),
                Optional("target_order_param", TriggerValueType.Integer),
                Choice("target_select", false,
                    Option(0x1001, "前 K 个"), Option(0x1002, "流式选择前 K 个")),
                Optional("target_max_count", TriggerValueType.Integer), Optional("target_self", TriggerValueType.Boolean)
            });
        }

        private static TriggerParameterDescriptor[] WithContinuous(params TriggerParameterDescriptor[] parameters)
        {
            return Append(parameters, new[]
            {
                Optional("continuous_process_id", TriggerValueType.Integer),
                Optional("continuous_tag_template_id", TriggerValueType.Integer),
                Optional("trigger_ids", TriggerValueType.IntegerList),
                Optional("interval_ms", TriggerValueType.Integer),
                Optional("interval_trigger_ids", TriggerValueType.IntegerList)
            });
        }

        private static TriggerParameterDescriptor[] WithMagnitude(
            string amountGroup,
            params TriggerParameterDescriptor[] parameters)
        {
            var described = Append(parameters, new[]
            {
                amountGroup == null ? Optional("magnitude_terms", TriggerValueType.String) : OneOf(amountGroup, "magnitude_terms", TriggerValueType.String),
                amountGroup == null ? Optional("magnitude_value", TriggerValueType.Number) : OneOf(amountGroup, "magnitude_value", TriggerValueType.Number),
                Choice("magnitude_type", false,
                    Option(0, "固定值"), Option(1, "等级曲线"), Option(2, "属性"),
                    Option(3, "时间衰减"), Option(5, "上下文数值"), Option(6, "技能等级参数")),
                Choice("magnitude_level_source", false, Option(0, "Skill level"), Option(1, "Current hero level")),
                Optional("magnitude_coefficient", TriggerValueType.Number),
                Optional("magnitude_attribute", TriggerValueType.Integer),
                Optional("magnitude_duration", TriggerValueType.Number),
                Choice("magnitude_decay", false,
                    Option(0, "线性"), Option(1, "指数"), Option(2, "对数"),
                    Option(3, "缓出"), Option(4, "缓入"), Option(5, "缓入缓出")),
                Optional("magnitude_context_key", TriggerValueType.String),
                amountGroup == null ? Optional("magnitude_parameter", TriggerValueType.String) : OneOf(amountGroup, "magnitude_parameter", TriggerValueType.String),
                Choice("magnitude_secondary_type", false,
                    Option(0, "固定值"), Option(1, "等级曲线"), Option(2, "属性"),
                    Option(3, "时间衰减"), Option(5, "上下文数值"), Option(6, "技能等级参数")),
                Optional("magnitude_secondary_value", TriggerValueType.Number),
                Optional("magnitude_secondary_coefficient", TriggerValueType.Number),
                Optional("magnitude_secondary_coefficient_parameter", TriggerValueType.String),
                Optional("magnitude_secondary_attribute", TriggerValueType.Integer),
                Optional("magnitude_secondary_duration", TriggerValueType.Number),
                Choice("magnitude_secondary_decay", false,
                    Option(0, "线性"), Option(1, "指数"), Option(2, "对数"),
                    Option(3, "缓出"), Option(4, "缓入"), Option(5, "缓入缓出")),
                Optional("magnitude_secondary_context_key", TriggerValueType.String),
                Optional("magnitude_secondary_parameter", TriggerValueType.String),
                Choice("magnitude_combine", false,
                    Option(0, "相加"), Option(1, "相乘"), Option(2, "覆盖")),
                Choice("magnitude_source_role", false,
                    Option(0, "归因实体"), Option(1, "技能施法者"), Option(2, "所有者"),
                    Option(3, "根所有者"), Option(4, "目标"), Option(5, "自身"), Option(6, "子实体")),
                Choice("magnitude_evaluation", false, Option(0, "实时"), Option(1, "快照")),
                OptionalOutput("magnitude_capture", TriggerValueType.Number)
            });
            var curves = new TriggerParameterDescriptor[64];
            for (var i = 0; i < 32; i++)
            {
                curves[i] = Optional("magnitude_curve_" + i, TriggerValueType.Number);
                curves[i + 32] = Optional("magnitude_secondary_curve_" + i, TriggerValueType.Number);
            }
            return Append(described, curves);
        }

        private static TriggerParameterDescriptor[] Append(
            TriggerParameterDescriptor[] first, TriggerParameterDescriptor[] second)
        {
            var result = new TriggerParameterDescriptor[first.Length + second.Length];
            Array.Copy(first, result, first.Length);
            Array.Copy(second, 0, result, first.Length, second.Length);
            return result;
        }

        private sealed class MobaConfigReferenceProvider :
            ITriggerAuthoringReferenceProvider,
            ITriggerAuthoringReferenceLocator
        {
            private const string ResourceRoot =
                "Packages/com.abilitykit.demo.moba.view.runtime/Resources/moba/";
            private readonly Func<IReadOnlyList<MobaBattleScenarioConfigEntry>> _getEntries;
            private readonly string _resourceName;
            private IReadOnlyList<MobaBattleScenarioConfigEntry> _cachedEntries;
            private IReadOnlyList<TriggerAuthoringReferenceOption> _cachedOptions =
                Array.Empty<TriggerAuthoringReferenceOption>();
            private readonly Dictionary<int, TriggerAuthoringReferenceOption> _byId =
                new Dictionary<int, TriggerAuthoringReferenceOption>();

            public MobaConfigReferenceProvider(
                string semanticId,
                Func<IReadOnlyList<MobaBattleScenarioConfigEntry>> getEntries,
                string resourceName)
            {
                SemanticId = semanticId;
                _getEntries = getEntries;
                _resourceName = resourceName ?? string.Empty;
            }

            public string SemanticId { get; }
            public TriggerValueType StorageType => TriggerValueType.Integer;

            public IReadOnlyList<TriggerAuthoringReferenceOption> GetOptions(
                TriggerAuthoringReferenceContext context)
            {
                EnsureCache();
                return _cachedOptions;
            }

            public bool TryGet(
                long value,
                TriggerAuthoringReferenceContext context,
                out TriggerAuthoringReferenceOption option)
            {
                EnsureCache();
                option = null;
                return value >= int.MinValue && value <= int.MaxValue &&
                       _byId.TryGetValue((int)value, out option);
            }

            public bool TryGetTarget(
                long value,
                TriggerAuthoringReferenceContext context,
                out UnityEngine.Object target)
            {
                target = null;
                if (string.IsNullOrWhiteSpace(_resourceName)) return false;
                if (SemanticId == TagRuleGroupSemanticId || SemanticId == ActiveGameplayTagSemanticId)
                {
                    target = AssetDatabase.LoadAssetAtPath<TextAsset>(
                        "Packages/com.abilitykit.demo.moba.view.runtime/Resources/luban/moba/" + _resourceName + ".json");
                    return target != null;
                }
                var splitPath = ResourceRoot + _resourceName + "/" +
                                _resourceName + "_" + value + ".json";
                target = AssetDatabase.LoadAssetAtPath<TextAsset>(splitPath);
                if (target != null) return true;
                target = AssetDatabase.LoadAssetAtPath<TextAsset>(
                    ResourceRoot + _resourceName + ".json");
                return target != null;
            }

            private void EnsureCache()
            {
                var entries = _getEntries?.Invoke();
                if (ReferenceEquals(entries, _cachedEntries)) return;
                _cachedEntries = entries;
                _byId.Clear();
                if (entries == null || entries.Count == 0)
                {
                    _cachedOptions = Array.Empty<TriggerAuthoringReferenceOption>();
                    return;
                }

                var options = new List<TriggerAuthoringReferenceOption>(entries.Count);
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry == null) continue;
                    var option = ToOption(entry);
                    options.Add(option);
                    _byId[entry.Id] = option;
                }
                _cachedOptions = options;
            }

            private static TriggerAuthoringReferenceOption ToOption(MobaBattleScenarioConfigEntry entry)
            {
                return new TriggerAuthoringReferenceOption(
                    entry.Id,
                    entry.Name,
                    string.IsNullOrWhiteSpace(entry.Group) ? entry.Kind.ToString() : entry.Group,
                    entry.Kind + " configuration");
            }
        }
    }
}
#endif

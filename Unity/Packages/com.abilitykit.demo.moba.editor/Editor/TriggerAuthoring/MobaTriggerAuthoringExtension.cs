#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Predicates;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Game.Editor;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using static AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaTriggerAuthoringSemanticIds;

namespace AbilityKit.Demo.Moba.Editor.TriggerAuthoring
{
    public sealed class MobaTriggerAuthoringExtension : ITriggerAuthoringExtension, ITriggerAuthoringExternalReferenceProvider,
        ITriggerAuthoringPayloadOptionsProvider
    {
        public const string ExtensionId = "abilitykit.demo.moba";

        public string Id => ExtensionId;

        internal static IReadOnlyList<TriggerAuthoringPayloadFieldId> BuffRemoveFieldIds { get; } =
            ResolveGeneratedFieldIds(typeof(BuffTriggerContext));

        internal static IReadOnlyList<TriggerAuthoringPayloadFieldId> ResolveGeneratedFieldIds(Type payloadType, bool subscription = false,
            IReadOnlyList<MobaPayloadFieldDescriptor> configuredFields = null) =>
            MobaTriggerEventCatalog.TryGetPayloadFields(payloadType, out var fields)
                ? Array.AsReadOnly(fields.Concat(configuredFields ?? Array.Empty<MobaPayloadFieldDescriptor>())
                    .Where(field => (!subscription || !field.AuthoringDirectOnly) && !string.IsNullOrEmpty(field.FieldIdLabel))
                    .Select(field => new TriggerAuthoringPayloadFieldId(field.Path, field.FieldIdLabel, field.SupportsInt, payloadType)).ToArray())
                : null;

        private readonly Dictionary<Type, MobaPayloadFieldDescriptor[]> _configuredFields = new Dictionary<Type, MobaPayloadFieldDescriptor[]>();
        private readonly Lazy<MobaConfigDatabase> _publishedConfig = new Lazy<MobaConfigDatabase>(() =>
        {
            try { return MobaExplainWorkbenchTools.ReadPublishedConfig(); }
            catch (Exception error)
            {
                Debug.LogWarning("[MOBA TriggerAuthoring] 无法读取发布配置，暂不提供动态字段选项：" + error.Message);
                return null;
            }
        });

        private static bool MatchesPayload(TriggerEventDefinitionData definition, Type type) =>
            definition != null && type != null && (definition.PayloadType == type.Name || definition.PayloadType == type.FullName);

        private static Type ResolveEventPayload(TriggerDefinitionData trigger, Type typedPayload) =>
            TriggerAuthoringRuntimeExporter.TryParseScope(trigger.Scope, out var scope)
                ? MobaTriggerEventCatalog.ResolveSubscriptionPayloadType(trigger.Event, typedPayload, (TriggerPlanScope)scope)
                : typedPayload;

        TriggerEventDefinitionData ITriggerAuthoringPayloadOptionsProvider.ResolveEventPayload(
            TriggerDefinitionData trigger, TriggerEventDefinitionData definition)
        {
            var typedPayload = MobaTriggerEventCatalog.ResolveConfirmedEventType(trigger.Event);
            if (!MatchesPayload(definition, typedPayload)) return null;
            var payload = ResolveEventPayload(trigger, typedPayload);
            if (payload == typedPayload || !MobaTriggerEventCatalog.TryGetPayloadFields(payload, out var fields)) return null;
            return TriggerEventDescriptorCatalog.WithPayload(definition, payload.FullName, fields.Where(field => !field.AuthoringDirectOnly)
                .Select(field => DescribePayloadField(field, field.Path)).ToArray());
        }

        private MobaPayloadFieldDescriptor[] GetConfiguredFields(Type type)
        {
            if (!MobaGeneratedPayloadAccessorManifest.TryGetDynamicFields(type, out var catalog))
                return Array.Empty<MobaPayloadFieldDescriptor>();
            if (!_configuredFields.TryGetValue(type, out var fields))
            {
                var configs = _publishedConfig.Value;
                fields = configs == null ? Array.Empty<MobaPayloadFieldDescriptor>() : catalog.EnumerateFields(configs).ToArray();
                _configuredFields.Add(type, fields);
            }
            return fields;
        }

        IReadOnlyList<TriggerPayloadFieldData> ITriggerAuthoringPayloadOptionsProvider.GetConfiguredEventFields(
            TriggerDefinitionData trigger, TriggerEventDefinitionData definition)
        {
            var type = ResolveEventPayload(trigger, MobaTriggerEventCatalog.ResolveConfirmedEventType(trigger.Event));
            return !MatchesPayload(definition, type) ? null : GetConfiguredFields(type).Where(field => !field.AuthoringDirectOnly)
                .Select(field => DescribePayloadField(field, field.Path + "（配置参数，依具体实例取值）")).ToArray();
        }

        IReadOnlyList<TriggerAuthoringPayloadFieldId> ITriggerAuthoringPayloadOptionsProvider.GetEventFieldIds(
            TriggerDefinitionData trigger, TriggerEventDefinitionData definition)
        {
            var type = ResolveEventPayload(trigger, MobaTriggerEventCatalog.ResolveConfirmedEventType(trigger.Event));
            return !MatchesPayload(definition, type) ? null : ResolveGeneratedFieldIds(type, subscription: true, configuredFields: GetConfiguredFields(type));
        }

        private static TriggerPayloadFieldData DescribePayloadField(MobaPayloadFieldDescriptor field, string label) => new TriggerPayloadFieldData
        {
            Path = field.Path,
            DisplayName = label,
            Type = field.ValueKind switch
            {
                PayloadAccessorValueKind.Double or PayloadAccessorValueKind.DoubleOnly or PayloadAccessorValueKind.Fixed64 => TriggerValueType.Number,
                PayloadAccessorValueKind.Bool => TriggerValueType.Boolean,
                _ => TriggerValueType.Integer,
            },
        };

        IReadOnlyList<TriggerAuthoringExternalReference> ITriggerAuthoringExternalReferenceProvider.FindExternalTriggerReferences(
            int triggerId, TriggerDefinitionData effectiveRule, ICollection<TriggerAuthoringDiagnostic> review)
        {
            var index = new BattleTriggerAnalysisIndex();
            var configs = MobaExplainWorkbenchTools.ReadPublishedConfig();
            index.LoadReferences(configs);
            var locations = index.References(triggerId);
            TriggerPlanJsonDatabase.Record record = default;
            if (locations.Any(location => location.Entry == MobaTriggerEntryKind.PassiveSubscription))
                MobaExplainWorkbenchTools.ReadPublishedTriggerPlans().TryGetRecordByTriggerId(triggerId, out record);
            if (effectiveRule != null && effectiveRule.Id == triggerId)
                ReviewPayloadReads(effectiveRule, locations, record, review, configs);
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
            TriggerPlanJsonDatabase.Record record, ICollection<TriggerAuthoringDiagnostic> review, MobaConfigDatabase configs = null)
        {
            var reads = new List<PayloadRead>();
            if (rule.Enabled)
            {
                CollectNodeReads(rule.Condition, "条件", reads);
                CollectNodeReads(rule.Actions, "动作", reads, actions: true);
            }

            var root = $"规则 #{rule.Id}";
            if (reads.Count == 0)
            {
                review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-SCOPE", TriggerAuthoringDiagnosticSeverity.Info, root,
                    "规则当前节点未发现启用的显式载荷读取或已声明的间接字段引用；不核对表达式、专用节点的隐式读取或子规则。"));
                return;
            }

            review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-SCOPE", TriggerAuthoringDiagnosticSeverity.Info, root,
                $"核对 {reads.Count} 处显式载荷读取或已声明的间接字段引用。仅核对已索引的入口、静态访问器及当前配置声明的动态字段，不覆盖动态调用、表达式、未声明的隐式读取、外部节点组或子规则，也不保证具体技能或实例取值。"));

            var scopeKnown = TriggerAuthoringRuntimeExporter.TryParseScope(rule.Scope, out var scope);
            var passiveMatches = scopeKnown && scope == (int)TriggerPlanScope.OwnerBound && rule.EntryMode == TriggerEntryMode.Event &&
                record.TriggerId == rule.Id && string.Equals(rule.Event?.Trim(), record.EventName, StringComparison.Ordinal);
            var directMatches = scopeKnown && scope == (int)TriggerPlanScope.Global;
            var groups = locations.GroupBy(location => (location.Entry,
                Payload: (location.Entry == MobaTriggerEntryKind.PassiveSubscription ? passiveMatches : directMatches)
                    ? BattleTriggerAnalysisIndex.ResolvePayloadType(location.Entry, record) : null)).ToArray();

            if (groups.Length == 0 || (rule.EntryMode == TriggerEntryMode.Event &&
                    !groups.Any(group => group.Key.Entry == MobaTriggerEntryKind.PassiveSubscription && group.Key.Payload != null)))
                review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNKNOWN", TriggerAuthoringDiagnosticSeverity.Warning, root,
                    "没有可核对的配置调用方，或草稿的事件订阅不在本批已核对入口内；无法确认该入口的字段。"));

            var support = new MobaPayloadReadSupport(configs);
            foreach (var group in groups)
            {
                var payload = group.Key.Payload;
                var caller = group.First().Label;
                var count = group.Count();
                if (count > 1) caller += $" 等 {count} 处";
                if (payload == null || !MobaTriggerEventCatalog.TryGetPayloadFields(payload, out var fields))
                {
                    review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNKNOWN", TriggerAuthoringDiagnosticSeverity.Warning, caller,
                        payload == null ? "入口或载荷类型未确认，无法核对字段。" : $"{payload.Name} 的字段访问器未纳入本批核对。"));
                    continue;
                }

                var supported = 0;
                var skipped = 0;
                foreach (var read in reads)
                {
                    if (read.Invalid)
                    {
                        review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNREADABLE", TriggerAuthoringDiagnosticSeverity.Warning, read.Path,
                            $"{caller}：间接载荷字段 ID 必须为有效的非零整数。"));
                        continue;
                    }
                    if (read.ReadOn != null && !read.ReadOn.IsAssignableFrom(payload))
                    {
                        skipped++;
                        continue;
                    }

                    if (!read.FieldId.HasValue || !support.TryGetSupport(payload,
                            read.FieldId.Value, read.ReadKind, out var supportsField))
                    {
                        review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNKNOWN", TriggerAuthoringDiagnosticSeverity.Warning, read.Path,
                            $"{caller}：字段「{read.Field}」的 ID、值类型或配置依赖不在静态核对范围内。"));
                        continue;
                    }

                    var field = read.Field;
                    if (read.Indirect && supportsField)
                        field = fields.Where(item => item.Id == read.FieldId.Value || SkillRulePayloadFields.LegacyFieldId(item.Path) == read.FieldId.Value)
                            .Select(item => item.Path).FirstOrDefault() ?? field;
                    var unavailable = supportsField ? UnavailableAtStage(payload, group.Key.Entry, field)
                        : $"{payload.Name} 的{(read.ReadKind == MobaPayloadFieldReadKind.Int ? "整数" : "数值")}访问器不支持该字段。";
                    if (unavailable == null) supported++;
                    else review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-UNREADABLE", TriggerAuthoringDiagnosticSeverity.Warning, read.Path,
                        $"{caller}：字段「{field}」不可读。{unavailable}"));
                }

                if (supported > 0 && supported + skipped == reads.Count)
                    review.Add(new TriggerAuthoringDiagnostic("MOBA-PAYLOAD-SUPPORTED", TriggerAuthoringDiagnosticSeverity.Info, caller,
                        $"{payload.Name} 的访问器静态或配置目录支持这 {supported} 处读取。"));
            }
        }

        private sealed class PayloadRead
        {
            internal string Path;
            internal string Field;
            internal int? FieldId;
            internal MobaPayloadFieldReadKind ReadKind = MobaPayloadFieldReadKind.Double;
            internal Type ReadOn;
            internal bool Indirect;
            internal bool Invalid;
        }

        private static string UnavailableAtStage(Type payload, MobaTriggerEntryKind entry, string field)
        {
            if (entry == MobaTriggerEntryKind.PassiveSubscription &&
                MobaGeneratedPayloadAccessorManifest.TryGetFields(payload, out var fields) &&
                fields.Any(item => item.Path == field && item.AuthoringDirectOnly))
                return "该字段仅用于直接调用，不在事件订阅的作者化读取契约内。";
            return BattleTriggerAnalysisIndex.UnavailableAtStage(entry, field);
        }

        private static void CollectNodeReads(TriggerNodeData node, string path, ICollection<PayloadRead> reads, bool actions = false)
        {
            if (node == null || !node.Enabled) return;
            var nodePath = $"{path} / {node.Type}";
            CollectArgumentReads(node.Arguments, nodePath, reads);
            if (actions) CollectIndirectReads(node, nodePath, reads);
            CollectNodeReads(node.Condition, nodePath + " / 分支条件", reads);
            if (node.Children != null)
                for (var index = 0; index < node.Children.Count; index++)
                    CollectNodeReads(node.Children[index], $"{nodePath} / 子节点[{index + 1}]", reads, actions);
            if (node.ElseChildren != null)
                for (var index = 0; index < node.ElseChildren.Count; index++)
                    CollectNodeReads(node.ElseChildren[index], $"{nodePath} / 否则[{index + 1}]", reads, actions);
        }

        private static void CollectArgumentReads(IReadOnlyList<TriggerArgumentData> arguments, string path,
            ICollection<PayloadRead> reads)
        {
            if (arguments == null) return;
            foreach (var argument in arguments)
            {
                var value = argument?.Value;
                if (value == null) continue;
                var argumentPath = $"{path} / {argument.Name}";
                if (value.Source == TriggerValueSource.Payload && !string.IsNullOrWhiteSpace(value.Path))
                    reads.Add(new PayloadRead
                    {
                        Path = argumentPath,
                        Field = value.Path,
                        FieldId = value.Type is TriggerValueType.Integer or TriggerValueType.Number or TriggerValueType.Boolean or
                            TriggerValueType.Entity or TriggerValueType.ObjectId ? SkillRulePayloadFields.FieldId(value.Path) : (int?)null
                    });
                else if (value.Source == TriggerValueSource.Constant && value.Type == TriggerValueType.Object)
                    CollectArgumentReads(value.Fields, argumentPath, reads);
            }
        }

        private static void CollectIndirectReads(TriggerNodeData node, string path, ICollection<PayloadRead> reads)
        {
            if (string.IsNullOrEmpty(node.Type)) return;
            var contracts = MobaPlanActionPayloadReferences.ForAction(PlanActionRegisterUtil.GetActionId(node.Type)).ToArray();
            if (contracts.Length == 0) return;
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            var arguments = TriggerAuthoringArgumentPathResolver.EnumerateRuntimeActionArguments(node.Arguments, path, diagnostics).ToArray();
            var duplicateNames = arguments.GroupBy(argument => argument.Name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1);
            foreach (var contract in contracts)
            {
                if (diagnostics.Count != 0 || duplicateNames)
                {
                    reads.Add(new PayloadRead { Path = path, Field = string.Join(" / ", contract.Aliases), ReadOn = contract.ReadOn, Indirect = true });
                    continue;
                }
                foreach (var argument in arguments)
                {
                    if (!MobaPlanActionSchemaBase<object>.IsAlias(argument.Name, contract.Aliases)) continue;
                    var read = new PayloadRead
                    {
                        Path = argument.Path.Replace(".arguments.", " / ").Replace(".fields.", " / "),
                        Field = argument.Name,
                        ReadKind = contract.ReadKind,
                        ReadOn = contract.ReadOn,
                        Indirect = true
                    };
                    if (TryGetConstantFieldId(argument.Value, argument.ListItem, out var number))
                    {
                        if (!MobaPlanActionPayloadReferences.TryResolveFieldId(number, out var fieldId) || (fieldId == 0 && !contract.AllowsZero))
                            read.Invalid = true;
                        else if (fieldId == 0) break;
                        else
                        {
                            read.FieldId = fieldId;
                            read.Field = $"{argument.Name} (ID {fieldId})";
                        }
                    }
                    reads.Add(read);
                    break;
                }
            }
        }

        private static bool TryGetConstantFieldId(TriggerValueRefData value, long? listItem, out double number)
        {
            number = 0;
            if (listItem.HasValue)
            {
                number = listItem.Value;
                return true;
            }
            if (value == null || value.Source != TriggerValueSource.Constant) return false;
            switch (value.Type)
            {
                case TriggerValueType.Integer:
                case TriggerValueType.Entity:
                case TriggerValueType.ObjectId:
                    number = value.IntegerValue;
                    return true;
                case TriggerValueType.Number:
                    number = value.NumberValue;
                    return true;
                case TriggerValueType.Boolean:
                    number = value.BooleanValue ? 1 : 0;
                    return true;
                default:
                    return false;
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
                foreach (var declaration in MobaTriggerEventCatalog.EnumerateDeclaredMappings()
                             .OrderBy(mapping => mapping.EventIdOrPrefix, StringComparer.Ordinal))
                {
                    MobaTriggerEventCatalog.TryGetPayloadFields(declaration.ArgsType, out var fields);
                    var payloadFields = fields.Where(field => !field.AuthoringDirectOnly)
                        .Select(field => DescribePayloadField(field, field.Path)).ToList();
                    var definition = TriggerEventCatalogAssemblyScanner.CreateDefinition(
                        declaration.EventIdOrPrefix, declaration.ArgsType, declaration.IsPrefix, typeof(MobaTriggerEventAttribute), payloadFields);
                    context.RegisterSubscriptionEvent(definition, declaration.ArgsType, authoritativeFields: true);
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
            foreach (var predicate in MobaPlanPredicateFunctions.DirectAuthoringPredicates)
                FunctionConditionCompiler.RegisterFixed(context, predicate.NodeType, predicate.DisplayName, predicate.Category,
                    predicate.FunctionKey, FromSlot(predicate.Left), FromSlot(predicate.Right), predicate.RequireAny);

            RegisterSelectedConditions(context);
            HealthPercentConditionCompiler.Register(context);

            static ConditionArgument FromSlot(MobaPlanPredicateFunctions.ConstantIdSlot slot) => slot == null ? null :
                ConstantConditionArgument.PositiveId(slot.Name, slot.SemanticId, slot.Diagnostic, slot.Required);
        }

        /// <summary>
        /// 声明由编译期常量选择函数的条件；字段布局与运行时槽位分别显式指定。
        /// </summary>
        private static void RegisterSelectedConditions(TriggerAuthoringExtensionContext context)
        {
            const string optionsName = "options";
            const string targetName = "target";
            const string modeName = "mode";
            var buffId = new ConditionArgument(Reference(CombatPredicateContracts.Argument.BuffId, BuffSemanticId),
                "buff.id", "buff." + CombatPredicateContracts.Argument.BuffId, optionsName + ".id", optionsName + "." + CombatPredicateContracts.Argument.BuffId);
            var checkStack = new ConditionArgument(Optional(CombatPredicateContracts.Argument.CheckStack, TriggerValueType.Boolean),
                optionsName + "." + CombatPredicateContracts.Argument.CheckStack);
            var targetMode = new ConstantConditionArgument(ParticipantChoice(CombatPredicateContracts.Argument.TargetMode, false),
                ("TRG2021", "has_buff 的 target_mode 必须是常量，以便选择运行时谓词。"),
                aliases: new[] { optionsName + "." + CombatPredicateContracts.Argument.TargetMode, targetName + "." + modeName,
                    targetName + "." + CombatPredicateContracts.Argument.TargetMode });
            FunctionConditionCompiler.RegisterSelected(context,
                Condition(CombatPredicateContracts.Type.HasBuff, "拥有增益效果", "Condition/Combat",
                    buffId.Descriptor, checkStack.Descriptor, targetMode.Descriptor,
                    ObjectParameter(optionsName, false, checkStack.DescribeInObject(optionsName), targetMode.DescribeInObject(optionsName)),
                    ObjectParameter(targetName, false, targetMode.DescribeInObject(targetName, modeName), targetMode.DescribeInObject(targetName))),
                targetMode, new ConstantChoiceMap(CombatPredicateContracts.Function.HasBuffOwner,
                    ((int)CombatPredicateTargetMode.Target, CombatPredicateContracts.Function.HasBuff)),
                buffId, checkStack, selectAfterArguments: true);

            var classificationDiagnostic = ("TRG2027", "参与者为 0=Target/1=Source，实体分类和可选单位子类必须为有效枚举常量。");
            var participant = new ConstantConditionArgument(ParticipantChoice(CombatPredicateContracts.Argument.Participant, true),
                classificationDiagnostic, groupDiagnostic: true);
            var mainType = new ConstantConditionArgument(Required(CombatPredicateContracts.Argument.MainType, TriggerValueType.Integer),
                classificationDiagnostic, IsDefinedClassification<EntityMainType>, groupDiagnostic: true);
            var unitSubType = new ConstantConditionArgument(Optional(CombatPredicateContracts.Argument.UnitSubType, TriggerValueType.Integer),
                classificationDiagnostic, IsDefinedClassification<UnitSubType>, groupDiagnostic: true);
            FunctionConditionCompiler.RegisterSelected(context,
                Condition(CombatPredicateContracts.Type.PayloadActorType, "事件参与者实体分类", "Condition/Context",
                    participant.Descriptor, mainType.Descriptor, unitSubType.Descriptor),
                participant, new ConstantChoiceMap(null,
                    ((int)CombatPredicateTargetMode.Target, CombatPredicateContracts.Function.PayloadActorType),
                    ((int)CombatPredicateTargetMode.Source, CombatPredicateContracts.Function.PayloadSourceActorType)),
                mainType, unitSubType, constantConstraints: new[] { mainType, unitSubType });

            static bool IsDefinedClassification<TEnum>(double value) where TEnum : struct, Enum =>
                value > 0d && value <= int.MaxValue && Math.Truncate(value) == value &&
                Enum.IsDefined(typeof(TEnum), (int)value);
        }

        /// <summary>
        /// 同一份字段描述供编辑器和编译器使用；先读取正式名，再按声明顺序读取别名。
        /// </summary>
        private class ConditionArgument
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

            /// <summary>
            /// 嵌套作者化字段必须对应已声明的编译别名，来源、选项和语义均继承正式字段。
            /// </summary>
            internal TriggerParameterDescriptor DescribeInObject(string objectName, string memberName = null)
            {
                memberName ??= Descriptor.Name;
                var path = objectName + "." + memberName;
                if (!_names.Contains(path, StringComparer.Ordinal))
                    throw new InvalidOperationException($"Condition argument '{Descriptor.Name}' has no alias '{path}'.");
                return Descriptor.WithName(memberName);
            }

            internal bool IsPresent(TriggerAuthoringConditionArgumentContext context) => context.HasArgument(_names);

            internal TriggerAuthoringRuntimeValueRefDto Compile(TriggerAuthoringConditionCompilerContext context) =>
                context.CompileArgument(Descriptor.Required, _names);

            /// <summary>
            /// 尝试编译槽位；可选引用的空值由导出器处理，常量字段可额外拒绝非法值。
            /// </summary>
            internal virtual bool TryCompile(TriggerAuthoringConditionCompilerContext context, out TriggerAuthoringRuntimeValueRefDto value)
            {
                value = Compile(context);
                return !Descriptor.Required || value != null;
            }

            /// <summary>
            /// 普通引用由框架字段校验负责，常量字段可增加不依赖运行时计划的值约束。
            /// </summary>
            internal virtual bool Validate(TriggerAuthoringConditionArgumentContext context) => true;

            /// <summary>
            /// 读取编译期数值；可选字段缺省为零，显式传入非法值时不回退到默认值或低优先级别名。
            /// 由调用方决定如何报告失败，例如多个字段共用一条诊断。
            /// </summary>
            internal bool TryReadConstantNumber(TriggerAuthoringConditionArgumentContext context, out double value,
                Func<double, bool> accepts = null)
            {
                if (context.TryGetConstantNumber(out value, _names))
                    return accepts == null || accepts(value);
                if (!Descriptor.Required && !IsPresent(context))
                {
                    value = 0d;
                    return true;
                }
                return false;
            }

            internal void ReportError(TriggerAuthoringConditionArgumentContext context, string code, string message) =>
                context.ReportError(code, ".arguments." + Descriptor.Name, message);
        }

        /// <summary>
        /// 将单字段常量规则和导出诊断绑定到字段声明，可读取数值或原样编译为参数。
        /// </summary>
        private sealed class ConstantConditionArgument : ConditionArgument
        {
            private readonly Func<double, bool> _accepts;

            internal ConstantConditionArgument(TriggerParameterDescriptor descriptor, (string Code, string Message) diagnostic,
                Func<double, bool> accepts = null, bool groupDiagnostic = false, params string[] aliases)
                : base(descriptor.WithSourceRestriction(TriggerValueSourceMask.Constant, diagnostic, groupDiagnostic), aliases)
            {
                _accepts = accepts;
            }

            internal static ConstantConditionArgument PositiveId(string name, string semanticId,
                (string Code, string Message) diagnostic, bool required = true) => new(
                Reference(name, semanticId, required),
                diagnostic, id => id > 0 && id <= int.MaxValue && Math.Truncate(id) == id);

            internal bool TryRead(TriggerAuthoringConditionArgumentContext context, out double value)
            {
                if (TryReadConstantNumber(context, out value, _accepts)) return true;
                ReportInvalid(context);
                return false;
            }

            internal void ReportInvalid(TriggerAuthoringConditionArgumentContext context)
            {
                var diagnostic = Descriptor.InvalidSourceDiagnostic.Value;
                if (Descriptor.InvalidSourceDiagnosticAtArgumentGroup)
                    context.ReportError(diagnostic.Code, ".arguments", diagnostic.Message);
                else
                    ReportError(context, diagnostic.Code, diagnostic.Message);
            }

            internal override bool Validate(TriggerAuthoringConditionArgumentContext context) =>
                (!Descriptor.Required && !IsPresent(context)) || TryRead(context, out _);

            internal override bool TryCompile(TriggerAuthoringConditionCompilerContext context, out TriggerAuthoringRuntimeValueRefDto value)
            {
                value = null;
                if (!Descriptor.Required && !IsPresent(context)) return true;
                if (!Validate(context)) return false;
                value = Compile(context);
                return value != null;
            }
        }

        /// <summary>
        /// 显式声明编译期数值到函数键或比较操作的映射；未匹配时由声明决定拒绝还是使用回退值。
        /// </summary>
        private sealed class ConstantChoiceMap
        {
            private readonly string _fallback;
            private readonly (double Value, string Result)[] _choices;

            internal ConstantChoiceMap(string fallback, params (double Value, string Result)[] choices)
            {
                _fallback = fallback;
                _choices = choices;
            }

            internal string Resolve(double value)
            {
                foreach (var choice in _choices)
                    if (choice.Value == value) return choice.Result;
                return _fallback;
            }
        }

        /// <summary>
        /// 按声明选择计划函数并编译固定引用槽位；选择时机用于保持字段和组级诊断顺序。
        /// 字段自行负责校验和引用编译，编译器统一控制槽位顺序、失败处理与函数输出。
        /// </summary>
        private sealed class FunctionConditionCompiler : ITriggerAuthoringConditionCompiler, ITriggerAuthoringConditionArgumentValidator
        {
            private readonly Func<TriggerAuthoringConditionArgumentContext, string> _selectFunction;
            private readonly ConditionArgument _left;
            private readonly ConditionArgument _right;
            private readonly bool _selectAfterArguments;
            private readonly bool _stopOnArgumentFailure;

            internal FunctionConditionCompiler(Func<TriggerAuthoringConditionArgumentContext, string> selectFunction,
                ConditionArgument left = null, ConditionArgument right = null, bool selectAfterArguments = false,
                bool stopOnArgumentFailure = false)
            {
                _selectFunction = selectFunction;
                _left = left;
                _right = right;
                _selectAfterArguments = selectAfterArguments;
                _stopOnArgumentFailure = stopOnArgumentFailure;
            }

            /// <summary>
            /// 固定函数直接从槽位声明注册编辑器字段；可选组约束在字段编译前校验。
            /// 常量字段失败时按既有顺序短路，不编译后续槽位。
            /// </summary>
            internal static void RegisterFixed(TriggerAuthoringExtensionContext context, string type, string displayName, string category,
                string functionKey, ConditionArgument left = null, ConditionArgument right = null,
                (string Code, string Message)? requireAny = null)
            {
                var fields = left == null ? Array.Empty<TriggerParameterDescriptor>() :
                    right != null ? new[] { left.Descriptor, right.Descriptor } : new[] { left.Descriptor };
                context.RegisterCondition(Condition(type, displayName, category, fields),
                    new FunctionConditionCompiler(SelectFunction, left, right, stopOnArgumentFailure: true));

                string SelectFunction(TriggerAuthoringConditionArgumentContext compilerContext)
                {
                    if (requireAny.HasValue && (left == null || !left.IsPresent(compilerContext)) && (right == null || !right.IsPresent(compilerContext)))
                    {
                        var (code, message) = requireAny.Value;
                        compilerContext.ReportError(code, ".arguments", message);
                        return null;
                    }
                    return functionKey;
                }
            }

            /// <summary>
            /// 统一从常量选择字段和映射选择函数，并按声明顺序校验附加常量。
            /// 选择失败与附加约束失败共享显式的字段级或组级诊断；布局不决定槽位或选择时机。
            /// </summary>
            internal static void RegisterSelected(TriggerAuthoringExtensionContext context, TriggerTypeDescriptor descriptor,
                ConstantConditionArgument selector, ConstantChoiceMap choices, ConditionArgument left, ConditionArgument right,
                bool selectAfterArguments = false, params ConstantConditionArgument[] constantConstraints)
            {
                context.RegisterCondition(descriptor,
                    new FunctionConditionCompiler(SelectFunction, left, right, selectAfterArguments));

                string SelectFunction(TriggerAuthoringConditionArgumentContext compilerContext)
                {
                    if (!selector.TryRead(compilerContext, out var value)) return null;
                    var functionKey = choices.Resolve(value);
                    if (functionKey == null)
                    {
                        selector.ReportInvalid(compilerContext);
                        return null;
                    }
                    foreach (var constraint in constantConstraints)
                        if (!constraint.TryRead(compilerContext, out _)) return null;
                    return functionKey;
                }
            }

            /// <summary>
            /// 校验和编译使用同一选择时机、槽位顺序及短路规则；只有编译阶段生成参数引用。
            /// </summary>
            private string Prepare(TriggerAuthoringConditionArgumentContext context, Func<ConditionArgument, bool> visitLeft,
                Func<ConditionArgument, bool> visitRight)
            {
                string functionKey = null;
                if (!_selectAfterArguments && (functionKey = _selectFunction(context)) == null) return null;
                var leftValid = _left == null || visitLeft(_left);
                if (!leftValid && _stopOnArgumentFailure) return null;
                var rightValid = _right == null || visitRight(_right);
                if (!rightValid && _stopOnArgumentFailure) return null;
                if (_selectAfterArguments && (functionKey = _selectFunction(context)) == null) return null;
                return leftValid && rightValid ? functionKey : null;
            }

            public void ValidateArguments(TriggerAuthoringConditionArgumentContext context) =>
                Prepare(context, argument => argument.Validate(context), argument => argument.Validate(context));

            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                TriggerAuthoringRuntimeValueRefDto left = null;
                TriggerAuthoringRuntimeValueRefDto right = null;
                var functionKey = Prepare(context, argument => argument.TryCompile(context, out left),
                    argument => argument.TryCompile(context, out right));
                if (functionKey != null) context.EmitFunction(functionKey, left, right);
            }
        }

        /// <summary>
        /// 将生命百分比条件编译为载荷字段之间的缩放比较，不经运行时谓词函数。
        /// </summary>
        private sealed class HealthPercentConditionCompiler : ITriggerAuthoringConditionCompiler, ITriggerAuthoringConditionArgumentValidator
        {
            private static readonly ConstantConditionArgument Threshold = new(Required(CombatPredicateContracts.Argument.Threshold, TriggerValueType.Number),
                ("TRG2022", "导出 Runtime Plan 时，health_percent 的 threshold 必须是数值常量。"));
            private static readonly ConstantConditionArgument CompareType = new(Choice(CombatPredicateContracts.Argument.CompareType, false, GeneratedOptions(typeof(HealthPercentCompareType))),
                ("TRG2023", "health_percent 的 compare_type 必须是常量。"));
            private static readonly ConstantChoiceMap CompareOperators = new(null,
                ((int)HealthPercentCompareType.LessThan, "LessThan"),
                ((int)HealthPercentCompareType.GreaterThan, "GreaterThan"));

            internal static void Register(TriggerAuthoringExtensionContext context)
            {
                context.RegisterCondition(Condition(CombatPredicateContracts.Type.HealthPercent, "生命值百分比", "Condition/Combat",
                    Threshold.Descriptor, CompareType.Descriptor), new HealthPercentConditionCompiler());
            }

            /// <summary>
            /// 将百分数转为载荷最大生命值的倍率；比较方向沿用该条件自身的枚举契约。
            /// </summary>
            private static bool TryReadComparison(TriggerAuthoringConditionArgumentContext context, out double threshold, out string compareOp)
            {
                compareOp = null;
                if (!Threshold.TryRead(context, out threshold) || !CompareType.TryRead(context, out var compareValue)) return false;
                compareOp = CompareOperators.Resolve(compareValue);
                if (compareOp == null)
                {
                    CompareType.ReportError(context,
                        "TRG2024",
                        "health_percent 的 compare_type 必须为 0（小于）或 1（大于）。");
                    return false;
                }
                return true;
            }

            public void ValidateArguments(TriggerAuthoringConditionArgumentContext context) => TryReadComparison(context, out _, out _);

            public void Compile(TriggerAuthoringConditionCompilerContext context)
            {
                if (!TryReadComparison(context, out var threshold, out var compareOp)) return;

                context.EmitPayloadScaledComparison(
                    "target_hp",
                    "target_max_hp",
                    threshold / 100d,
                    compareOp);
            }
        }

        private static void RegisterActions(TriggerAuthoringExtensionContext context)
        {
            var defaults = MobaGeneratedPlanActionParameterCatalog.Enumerate()
                .Where(parameter => parameter.DefaultValue.HasValue)
                .ToDictionary(parameter => (parameter.ActionName, parameter.Name, parameter.Kind), parameter => parameter.DefaultValue.Value);
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate())
            {
                var fields = new List<TriggerParameterDescriptor>();
                foreach (var parameter in entry.Parameters)
                {
                    if (parameter.Kind == MobaPlanActionArgKind.TargetRequest)
                    {
                        fields.AddRange(WithTargets(entry.Name));
                        continue;
                    }
                    if (parameter.Kind == MobaPlanActionArgKind.Magnitude)
                    {
                        fields.AddRange(WithMagnitude(entry.Name, parameter.RequiredGroup));
                        continue;
                    }
                    var field = GeneratedActionParameter(parameter.Name, parameter.Kind, parameter.Required,
                        parameter.SemanticId, parameter.ValidateConstant, parameter.RequiredGroup, parameter.OptionEnum, entry.Name, constantOnly: parameter.ConstantOnly);
                    /*
                     * 只有独立可选标量使用生成解析器的缺省值初始化新字段；引用、备选组和自定义 Reader 不作推断。
                     */
                    if (!field.Required && field.Access == TriggerParameterAccess.Read &&
                        string.IsNullOrEmpty(field.SemanticId) && string.IsNullOrEmpty(field.RequiredGroup) &&
                        defaults.TryGetValue((entry.Name, parameter.Name, parameter.Kind), out var initial))
                        field.NumericCreationDefault = initial;
                    fields.Add(field);
                }
                context.RegisterAction(Action(entry.Name, entry.DisplayName, entry.Category, fields.ToArray()));
            }
        }
        private static TriggerTypeDescriptor Condition(
            string type, string displayName, string category, params TriggerParameterDescriptor[] parameters)
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Condition, type, displayName, category, 0, 0, parameters);
        }

        private static TriggerTypeDescriptor Action(
            string type, string displayName, string category, params TriggerParameterDescriptor[] parameters)
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Action, type, displayName, category, 0, 0, true, parameters)
            {
                RuntimeArgumentPresenceValidator = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(type),
                RuntimeNumericConstantValidator = MobaGeneratedPlanActionValidationCatalog.GetNumericConstantValidator(type),
                RuntimeTextLiteralValidator = MobaGeneratedPlanActionValidationCatalog.GetTextLiteralValidator(type)
            };
        }

        /// <summary>
        /// 将生成的纯数据参数投影为统一的编辑器描述；普通及组合字段的间接载荷语义均取自实际引用契约。
        /// </summary>
        private static TriggerParameterDescriptor GeneratedActionParameter(string name, MobaPlanActionArgKind kind,
            bool required, string semanticId, bool validateConstant, string requiredGroup, Type optionEnum, string actionName, string runtimeFieldName = null, bool constantOnly = false)
        {
            if (kind == MobaPlanActionArgKind.BlackboardIntegerOutput || kind == MobaPlanActionArgKind.BlackboardNumberOutput)
                return BlackboardOutput(name, kind == MobaPlanActionArgKind.BlackboardIntegerOutput
                    ? TriggerValueType.Integer : TriggerValueType.Number, required);
            var type = ScalarActionParameterType(kind, actionName, name);
            var sources = constantOnly ? TriggerValueSourceMask.Constant : TriggerValueSourceMask.All;
            var hasPayloadReference = MobaPlanActionPayloadReferences.TryGetReference(
                TriggeringConstants.GetActionId(actionName), runtimeFieldName ?? name, out var reference);
            if (hasPayloadReference)
            {
                semanticId = TriggerAuthoringSemanticIds.PayloadFieldId;
                validateConstant = false;
            }
            else if (semanticId == TriggerAuthoringSemanticIds.PayloadFieldId)
                throw new InvalidOperationException($"Action '{actionName}' has no payload reference contract for '{runtimeFieldName ?? name}'.");
            var descriptor = semanticId == null
                ? new TriggerParameterDescriptor(name, type, required, sources, TriggerParameterAccess.Read,
                    requiredGroup, optionEnum == null ? Array.Empty<TriggerParameterOption>() : GeneratedOptions(optionEnum))
                : new TriggerParameterDescriptor(name, type, semanticId, required, allowedSources: sources, requiredGroup: requiredGroup, semanticPolicy:
                    validateConstant ? TriggerParameterSemanticPolicy.ValidateConstant : TriggerParameterSemanticPolicy.None);
            if (hasPayloadReference)
            {
                descriptor.PayloadFieldReadType = reference.ReadKind == MobaPayloadFieldReadKind.Double ? TriggerValueType.Number : TriggerValueType.Integer;
                descriptor.PayloadFieldReadOn = reference.ReadOn;
            }
            return descriptor;
        }

        private static TriggerValueType ScalarActionParameterType(MobaPlanActionArgKind kind, string actionName, string parameterName) => kind switch
        {
            MobaPlanActionArgKind.Int => TriggerValueType.Integer,
            MobaPlanActionArgKind.PositiveIntList => TriggerValueType.IntegerList,
            MobaPlanActionArgKind.Enum => TriggerValueType.Integer,
            MobaPlanActionArgKind.Float => TriggerValueType.Number,
            MobaPlanActionArgKind.NumericReference => TriggerValueType.Number,
            MobaPlanActionArgKind.String => TriggerValueType.String,
            MobaPlanActionArgKind.Bool or MobaPlanActionArgKind.BoolNonZero or MobaPlanActionArgKind.ConstantBool => TriggerValueType.Boolean,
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

        /// <summary>
        /// 统一生成及手写目录的黑板输出描述，保持可写来源约束一致。
        /// </summary>
        private static TriggerParameterDescriptor BlackboardOutput(string name, TriggerValueType type, bool required)
        {
            const TriggerValueSourceMask variables =
                TriggerValueSourceMask.Context |
                TriggerValueSourceMask.LocalBlackboard |
                TriggerValueSourceMask.GlobalBlackboard;
            return new TriggerParameterDescriptor(
                name,
                type,
                required,
                variables,
                TriggerParameterAccess.Output);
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

        /// <summary>
        /// 复用运行时参与者枚举的生成选项；各条件自行决定允许的编译值与函数选择。
        /// </summary>
        private static TriggerParameterDescriptor ParticipantChoice(string name, bool required) =>
            Choice(name, required, GeneratedOptions(typeof(CombatPredicateTargetMode)));

        /// <summary>
        /// 生成目录和显式描述共用枚举选项，不重复维护数值或反射枚举。
        /// </summary>
        private static TriggerParameterOption[] GeneratedOptions(Type enumType)
        {
            return MobaGeneratedPlanActionAuthoringCatalog.GetOptions(enumType)
                .Select(option => Option(option.Value, option.DisplayName)).ToArray();
        }

        /// <summary>
        /// 嵌套与平铺目标参数共用字段契约，仅在编辑器投影选项及引用交互。
        /// </summary>
        private static TriggerParameterDescriptor[] WithTargets(string actionName)
        {
            TriggerParameterDescriptor Project(MobaPlanActionCompositeField field, bool nested)
            {
                var name = nested ? MobaActionTargetSchemaReader.MemberName(field) : field.Name;
                var runtimeName = TriggerAuthoringArgumentPathResolver.ComposeRuntimeArgumentName(
                    nested ? MobaActionTargetSchemaReader.GroupName : null, name);
                return GeneratedActionParameter(name, field.Kind, false, field.SemanticId, true, null, field.OptionEnum, actionName, runtimeName);
            }

            var fields = MobaActionTargetSchemaReader.AuthoringFields;
            return new[] { ObjectParameter(MobaActionTargetSchemaReader.GroupName, false,
                fields.Select(field => Project(field, true)).ToArray()) }
                .Concat(fields.Select(field => Project(field, false))).ToArray();
        }

        /// <summary>
        /// 主次项共享选项与字段类型，保留原作者化顺序、金额备选组及输出约束。
        /// </summary>
        private static TriggerParameterDescriptor[] WithMagnitude(string actionName, string amountGroup)
        {
            return MobaEffectMagnitudeSchemaReader.Fields.Select(definition =>
            {
                var field = definition.Field;
                var group = definition.SuppliesAuthoringAmount ? amountGroup : null;
                return GeneratedActionParameter(field.Name, field.Kind, false, field.SemanticId, false, group, field.OptionEnum, actionName);
            }).ToArray();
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

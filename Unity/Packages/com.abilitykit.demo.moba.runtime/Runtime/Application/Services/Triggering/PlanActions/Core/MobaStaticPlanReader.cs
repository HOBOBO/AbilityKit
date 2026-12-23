using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 编辑器说明与验收工具共用的纯计划读取，不绑定世界、不执行条件和动作。
    /// </summary>
    internal static class MobaStaticPlanReader
    {
        private static readonly ILookup<int, (string ActionName, string Name, string[] Aliases, MobaPlanActionArgKind Kind, double? DefaultValue)> Parameters =
            MobaGeneratedPlanActionParameterCatalog.Enumerate().ToLookup(parameter => (int)TriggeringConstants.GetActionId(parameter.ActionName).Value);
        private static readonly ILookup<int, (string ActionName, MobaExecutionKind Kind, string IdField, string RequiredIdField, string NonZeroField, MobaExecutionKind NonZeroKind)> TraceCandidates =
            MobaGeneratedPlanActionTraceCandidateCatalog.Enumerate().ToLookup(candidate => (int)TriggeringConstants.GetActionId(candidate.ActionName).Value);
        private static readonly IReadOnlyDictionary<int, string> DisplayNames = MobaGeneratedPlanActionAuthoringCatalog.Enumerate()
            .ToDictionary(entry => (int)TriggeringConstants.GetActionId(entry.Name).Value, entry => entry.DisplayName);
        private static readonly ILookup<int, MobaPlanActionArgKind> AuthoringKinds = MobaGeneratedPlanActionAuthoringCatalog.Enumerate()
            .SelectMany(entry => entry.Parameters.Select(parameter => (Id: TriggeringConstants.GetActionId(entry.Name).Value, parameter.Kind)))
            .ToLookup(parameter => parameter.Id, parameter => parameter.Kind);
        private static readonly ILookup<int, (string ActionName, string DisplayName, string CanonicalField, string SemanticId)> ReferenceFields =
            MobaGeneratedPlanActionAuthoringCatalog.Enumerate().SelectMany(entry => entry.Parameters
                .Where(parameter => parameter.SemanticId != null &&
                    (parameter.Kind == MobaPlanActionArgKind.Int || parameter.Kind == MobaPlanActionArgKind.PositiveIntList))
                .Select(parameter => (ActionName: entry.Name, entry.DisplayName, CanonicalField: parameter.Name, parameter.SemanticId)))
            .ToLookup(field => (int)TriggeringConstants.GetActionId(field.ActionName).Value);

        /// <summary>
        /// 从作者化目录读取显示名称；未声明作者化信息的动作由调用方展示注册名称。
        /// </summary>
        internal static string ActionDisplayName(int actionId) => DisplayNames.TryGetValue(actionId, out var name) ? name : null;

        /// <summary>
        /// 识别作者化参数组，只解释声明支持的动作，不从任意字典键猜测能力。
        /// </summary>
        internal static bool DeclaresAuthoringKind(ActionCallPlan action, MobaPlanActionArgKind kind) =>
            AuthoringKinds[action.Id.Value].Contains(kind);

        /// <summary>
        /// 读取已声明目标组的查询模板引用；零表示无正 ID，空值表示不支持或不能静态确定。
        /// </summary>
        internal static int? ConfiguredTargetQueryId(ActionCallPlan action)
        {
            if (!DeclaresAuthoringKind(action, MobaPlanActionArgKind.TargetRequest)) return null;
            var value = ConstantNumber(action.Args, MobaActionTargetSchemaReader.QueryTemplate.Aliases);
            if (!value.HasValue || value.Value != Math.Truncate(value.Value) || value.Value >= int.MaxValue || value.Value < int.MinValue) return null;
            return value.Value > 0 ? (int)value.Value : 0;
        }

        /// <summary>
        /// 复用量值 Reader 的公式启用契约，仅说明已配置公式，不求值或推断结算结果。
        /// </summary>
        internal static bool HasConfiguredMagnitude(ActionCallPlan action) =>
            DeclaresAuthoringKind(action, MobaPlanActionArgKind.Magnitude) && MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(action.Args);

        /// <summary>
        /// 枚举生成 Schema 中带引用语义的已配置字段，不将对象引用误作执行结果。
        /// 保留未知值的配置键，同一规范字段的已知 ID 去重。
        /// </summary>
        internal static IEnumerable<(string ActionName, string DisplayName, string CanonicalField, string SemanticId, string Field, int Id)> EnumerateConfiguredReferences(ActionCallPlan action)
        {
            foreach (var reference in ReferenceFields[action.Id.Value])
            {
                var ids = new HashSet<int>();
                foreach (var (field, id) in ConfiguredIds(action, reference.CanonicalField))
                    if (id == 0 || ids.Add(id))
                        yield return (reference.ActionName, reference.DisplayName, reference.CanonicalField, reference.SemanticId, field, id);
            }
        }

        /// <summary>
        /// 判断动作是否声明某类潜在追踪，不要求配置值可静态读取。
        /// </summary>
        internal static bool DeclaresTraceKind(int actionId, MobaExecutionKind kind) => kind != MobaExecutionKind.None &&
            TraceCandidates[actionId].Any(candidate => candidate.Kind == kind || candidate.NonZeroKind == kind);

        /// <summary>
        /// 读取字段的潜在执行分类，仅解释静态可确定的选择字段，不检查关联 ID。
        /// 用于配置关系说明，不作为验收追踪候选。
        /// </summary>
        internal static MobaExecutionKind DeclaredTraceKind(ActionCallPlan action, string canonicalField)
        {
            var candidate = TraceCandidates[action.Id.Value].SingleOrDefault(item => item.IdField == canonicalField);
            return ResolveTraceKind(action, candidate.Kind, candidate.NonZeroField, candidate.NonZeroKind);
        }

        private static MobaExecutionKind ResolveTraceKind(ActionCallPlan action, MobaExecutionKind kind, string nonZeroField, MobaExecutionKind nonZeroKind)
        {
            if (nonZeroField == null) return kind;
            var selector = ConstantNumber(action, nonZeroField);
            return selector.HasValue ? selector.Value == 0 ? kind : nonZeroKind : MobaExecutionKind.None;
        }

        /// <summary>
        /// 根据生成的声明读取静态追踪候选，不执行动作、不推断动态值或不确定的关联 ID。
        /// RelatedId 为声明的关联 ID，未声明时为零。
        /// </summary>
        internal static IEnumerable<(MobaExecutionKind Kind, int ConfigId, int RelatedId, string IdField)> EnumerateTraceCandidates(ActionCallPlan action)
        {
            foreach (var candidate in TraceCandidates[action.Id.Value])
            {
                var kind = ResolveTraceKind(action, candidate.Kind, candidate.NonZeroField, candidate.NonZeroKind);
                if (kind == MobaExecutionKind.None) continue;
                var relatedId = 0;
                if (candidate.RequiredIdField != null)
                {
                    var relatedIds = ConfiguredIds(action, candidate.RequiredIdField).Take(2).ToArray();
                    if (relatedIds.Length != 1 || relatedIds[0].Id <= 0) continue;
                    relatedId = relatedIds[0].Id;
                }
                foreach (var id in ConfiguredIds(action, candidate.IdField).Select(item => item.Id).Where(id => id > 0).Distinct())
                    yield return (kind, id, relatedId, candidate.IdField);
            }
        }

        /// <summary>
        /// 判断规范参数是否由动作 Schema 声明，区分无此能力与参数值无法静态解析。
        /// </summary>
        internal static bool DeclaresParameter(ActionCallPlan action, string name) =>
            Parameters[action.Id.Value].Any(parameter => parameter.Name == name);

        /// <summary>
        /// 使用生成的规范字段名查找静态参数，未知或非标量字段不推断缺省值。
        /// </summary>
        internal static double? ConstantNumber(ActionCallPlan action, string name)
        {
            var parameter = Parameters[action.Id.Value].SingleOrDefault(candidate => candidate.Name == name);
            return parameter.DefaultValue.HasValue
                ? ConstantNumberOrDefault(action.Args, parameter.DefaultValue.Value, parameter.Aliases) : null;
        }

        /// <summary>
        /// 按声明区分单值和列表引用，保留实际配置键与未知项，不求值运行时引用。
        /// </summary>
        internal static IEnumerable<(string Field, int Id)> ConfiguredIds(ActionCallPlan action, string name)
        {
            var parameter = Parameters[action.Id.Value].SingleOrDefault(candidate => candidate.Name == name);
            if (parameter.Aliases == null || action.Args == null) yield break;
            var matches = action.Args.Where(pair => MobaPlanActionSchemaBase<object>.IsAlias(pair.Key, parameter.Aliases));
            if (parameter.Kind == MobaPlanActionArgKind.PositiveIntList)
            {
                foreach (var pair in matches)
                {
                    if (pair.Value.Kind != ActionArgKind.NumericValue || !TryReadPlainConstant(pair.Value.Ref, out var number))
                    {
                        yield return (pair.Key, 0);
                        continue;
                    }
                    var rounded = Math.Round(number);
                    if (rounded < int.MinValue || rounded > int.MaxValue) yield return (pair.Key, 0);
                    else if (rounded > 0) yield return (pair.Key, (int)rounded);
                }
                yield break;
            }
            if (parameter.Kind != MobaPlanActionArgKind.Int) yield break;
            var fields = matches.Take(2).ToArray();
            if (fields.Length > 0)
                yield return (fields[0].Key, fields.Length == 1 ? ConstantId(fields[0].Value) : 0);
        }

        internal static bool TryGetImmediateSequence(TriggerPlanJsonDatabase.Record record, out ActionCallPlan[] actions)
        {
            actions = Array.Empty<ActionCallPlan>();
            if (record.Plan.HasPredicate || record.Plan.Schedule.Mode != EScheduleMode.Transient ||
                !record.Plan.ExecutionControl.IsDefault) return false;
            var sequence = new List<ActionCallPlan>();
            if (record.ExecutionRoot != null)
            {
                if (!AppendImmediate(record.ExecutionRoot, sequence)) return false;
            }
            else
            {
                foreach (var action in record.Plan.Actions ?? Array.Empty<ActionCallPlan>())
                {
                    if (!IsImmediate(action)) return false;
                    sequence.Add(action);
                }
            }
            actions = sequence.ToArray();
            return true;
        }

        private static bool AppendImmediate(ITriggerPlanExecutable node, List<ActionCallPlan> actions)
        {
            if (node is not TriggerPlanExecutableBase executable || executable.HasEntryCondition) return false;
            if (node is ActionCallTriggerPlanExecutable leaf && IsImmediate(leaf.Action))
            {
                actions.Add(leaf.Action);
                return true;
            }
            if (node is not SequenceTriggerPlanExecutable sequence) return false;
            foreach (var child in sequence.Children)
                if (!AppendImmediate(child, actions)) return false;
            return true;
        }

        private static bool IsImmediate(ActionCallPlan action) =>
            action.ScheduleMode == EActionScheduleMode.Immediate && action.ExecutionPolicy == EActionExecutionPolicy.Immediate;

        internal static int ConstantId(ActionArgValue argument) => argument.Kind == ActionArgKind.NumericValue
            ? ConstantId(argument.Ref) : 0;

        internal static int ConstantId(NumericValueRef reference)
        {
            if (!TryReadPlainConstant(reference, out var value)) return 0;
            return value > 0 && value < int.MaxValue && value == Math.Truncate(value) ? (int)value : 0;
        }

        /// <summary>
        /// 只读取有限且未变换的常量，缺省值由调用者明确指定。
        /// </summary>
        internal static bool TryReadPlainConstant(NumericValueRef reference, out double number)
        {
            number = reference.ConstValue;
            return reference.Kind == ENumericValueRefKind.Const && IsUntransformed(reference) &&
                !double.IsNaN(number) && !double.IsInfinity(number);
        }

        internal static bool IsUntransformed(NumericValueRef reference) =>
            (!reference.HasScale || reference.Scale == 1) && !reference.HasMin && !reference.HasMax && reference.Offset == 0;

        internal static double? ConstantNumber(IReadOnlyDictionary<string, ActionArgValue> args, params string[] aliases)
            => ConstantNumberOrDefault(args, 0, aliases);

        private static double? ConstantNumberOrDefault(IReadOnlyDictionary<string, ActionArgValue> args, double defaultValue, params string[] aliases)
        {
            if (args == null || !args.Keys.Any(key => MobaPlanActionSchemaBase<object>.IsAlias(key, aliases))) return defaultValue;
            return TryFindUniqueArgument(args, out var argument, aliases) && argument.Kind == ActionArgKind.NumericValue &&
                TryReadPlainConstant(argument.Ref, out var number) ? number : (double?)null;
        }

        internal static bool TryFindUniqueArgument(IReadOnlyDictionary<string, ActionArgValue> args, out ActionArgValue value, params string[] aliases)
        {
            value = default;
            if (args == null) return false;
            var found = false;
            foreach (var property in args)
            {
                if (!MobaPlanActionSchemaBase<object>.IsAlias(property.Key, aliases)) continue;
                if (found) return false;
                value = property.Value;
                found = true;
            }
            return found;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 编辑器静态说明共用的纯计划读取，不绑定世界、不执行条件和动作。
    /// </summary>
    internal static class MobaStaticPlanReader
    {
        private static readonly ILookup<int, (string ActionName, string Name, string[] Aliases, MobaPlanActionArgKind Kind, double? DefaultValue)> Parameters =
            MobaGeneratedPlanActionParameterCatalog.Enumerate().ToLookup(parameter => (int)TriggeringConstants.GetActionId(parameter.ActionName).Value);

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

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Triggering.Runtime.Plan;
using RuntimeStableStringId = AbilityKit.Triggering.Eventing.StableStringId;

namespace AbilityKit.Ability.Editor.Utilities
{
    internal sealed class TriggerAuthoringArgumentValueMatch
    {
        public TriggerAuthoringArgumentValueMatch(
            TriggerValueRefData value,
            string pathSuffix,
            string alias)
        {
            Value = value;
            PathSuffix = pathSuffix ?? string.Empty;
            Alias = alias ?? string.Empty;
        }

        public TriggerValueRefData Value { get; }
        public string PathSuffix { get; }
        public string Alias { get; }
    }

    internal static class TriggerAuthoringArgumentPathResolver
    {
        public static TriggerAuthoringArgumentValueMatch FindValue(
            TriggerNodeData node,
            params string[] aliases)
        {
            return FindValue(null, node, string.Empty, false, null, null, aliases);
        }

        /// <summary>
        /// 按优先级解析计划编译所用的参数路径；仅允许从常量对象读取嵌套字段。
        /// </summary>
        internal static TriggerAuthoringArgumentValueMatch FindRuntimeValue(
            ICollection<TriggerAuthoringDiagnostic> diagnostics,
            TriggerNodeData node,
            string nodePath,
            params string[] aliases)
        {
            return FindValue(diagnostics, node, nodePath, true, null, null, aliases);
        }

        public static TriggerAuthoringArgumentValueMatch FindValue(
            ICollection<TriggerAuthoringDiagnostic> diagnostics,
            TriggerNodeData node,
            string nodePath,
            bool requireConstantObjectContainers,
            string diagnosticCode,
            string diagnosticMessage,
            params string[] aliases)
        {
            if (node?.Arguments == null || aliases == null) return null;
            var rejectedObjectRoots = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < aliases.Length; i++)
            {
                if (TryFindValue(
                    diagnostics,
                    node,
                    nodePath,
                    aliases[i],
                    requireConstantObjectContainers,
                    diagnosticCode,
                    diagnosticMessage,
                    rejectedObjectRoots,
                    out var match))
                {
                    return match;
                }
            }

            return null;
        }

        public static bool TryFindValue(
            TriggerNodeData node,
            string alias,
            out TriggerAuthoringArgumentValueMatch match)
        {
            return TryFindValue(null, node, string.Empty, alias, false, null, null, null, out match);
        }

        public static bool TryFindValue(
            ICollection<TriggerAuthoringDiagnostic> diagnostics,
            TriggerNodeData node,
            string nodePath,
            string alias,
            bool requireConstantObjectContainers,
            string diagnosticCode,
            string diagnosticMessage,
            ISet<string> rejectedObjectRoots,
            out TriggerAuthoringArgumentValueMatch match)
        {
            match = null;
            if (string.IsNullOrWhiteSpace(alias)) return false;
            var parts = alias.Split('.');
            if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0])) return false;
            var argument = FindArgument(node, parts[0]);
            var value = argument?.Value;
            if (value == null) return false;

            var pathSuffix = ".arguments." + parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                if (value.Type != TriggerValueType.Object || value.Fields == null) return false;
                if (requireConstantObjectContainers && value.Source != TriggerValueSource.Constant)
                {
                    AddRejectedObjectDiagnostic(
                        diagnostics,
                        nodePath,
                        pathSuffix,
                        diagnosticCode,
                        diagnosticMessage,
                        rejectedObjectRoots);
                    return false;
                }

                var field = FindField(value.Fields, parts[i]);
                value = field?.Value;
                if (value == null) return false;
                pathSuffix += ".fields." + parts[i];
            }

            match = new TriggerAuthoringArgumentValueMatch(value, pathSuffix, alias);
            return true;
        }

        public static TriggerArgumentData FindArgument(TriggerNodeData node, string name)
        {
            if (node?.Arguments == null) return null;
            return FindField(node.Arguments, name);
        }

        public static TriggerArgumentData FindField(IReadOnlyList<TriggerArgumentData> fields, string name)
        {
            if (fields == null || string.IsNullOrWhiteSpace(name)) return null;
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                if (field != null && string.Equals(field.Name, name, StringComparison.Ordinal)) return field;
            }

            return null;
        }

        public static string ComposeRuntimeArgumentName(string prefix, string fieldName)
        {
            prefix = prefix ?? string.Empty;
            fieldName = fieldName ?? string.Empty;
            if (string.IsNullOrEmpty(prefix)) return fieldName;
            if (string.IsNullOrEmpty(fieldName)) return prefix;
            return prefix + "_" + fieldName;
        }

        /// <summary>
        /// 按运行时编译顺序展开动作参数，供编译与静态审查共同使用。
        /// </summary>
        internal static IEnumerable<(string Name, string Path, TriggerValueRefData Value, bool Nested, long? ListItem)> EnumerateRuntimeActionArguments(
            IReadOnlyList<TriggerArgumentData> arguments, string path, ICollection<TriggerAuthoringDiagnostic> diagnostics,
            string prefix = null)
        {
            if (arguments == null) yield break;
            var ordered = new List<TriggerArgumentData>(arguments);
            ordered.Sort((left, right) => string.Compare(left?.Name, right?.Name, StringComparison.Ordinal));
            foreach (var argument in ordered)
            {
                if (argument == null || string.IsNullOrWhiteSpace(argument.Name)) continue;
                var nested = prefix != null;
                var name = ComposeRuntimeArgumentName(prefix, argument.Name);
                var argumentPath = path + (nested ? ".fields." : ".arguments.") + argument.Name;
                var value = argument.Value;
                if (value?.Type == TriggerValueType.Object)
                {
                    if (value.Source != TriggerValueSource.Constant)
                    {
                        diagnostics?.Add(new TriggerAuthoringDiagnostic("TRG2080", TriggerAuthoringDiagnosticSeverity.Error,
                            argumentPath + ".source", "仅当 Object 值为常量字段容器时，Runtime Plan 导出才能展开对象参数。"));
                        continue;
                    }
                    foreach (var leaf in EnumerateRuntimeActionArguments(value.Fields, argumentPath, diagnostics, name))
                        yield return leaf;
                }
                else if (value?.Type == TriggerValueType.IntegerList && value.Source == TriggerValueSource.Constant)
                {
                    var values = value.IntegerListValue;
                    if (values == null || values.Count == 0)
                    {
                        diagnostics?.Add(new TriggerAuthoringDiagnostic("TRG2031", TriggerAuthoringDiagnosticSeverity.Error,
                            argumentPath, "导出 Runtime Plan 时，IntegerList 常量必须至少包含一个值。"));
                        continue;
                    }
                    for (var index = 0; index < values.Count; index++)
                        yield return (index == 0 ? name : name + index.ToString(CultureInfo.InvariantCulture), argumentPath, value, nested, values[index]);
                }
                else yield return (name, argumentPath, value, nested, null);
            }
        }

        /// <summary>
        /// 与动作编译共用常量的数值表示；动态引用及显式类型化的字符串、布尔值不参与数值校验。
        /// </summary>
        internal static bool TryReadRuntimeNumericConstant(TriggerValueRefData value, bool typedActionValue, out double number)
        {
            number = 0d;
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
                case TriggerValueType.Boolean when !typedActionValue:
                    number = value.BooleanValue ? 1d : 0d;
                    return true;
                case TriggerValueType.String when !typedActionValue:
                    number = RuntimeStableStringId.Get("str:" + (value.StringValue ?? string.Empty));
                    return true;
                default:
                    return false;
            }
        }

        internal static bool TryReadTextLiteral(string name, TriggerValueRefData value, out KeyValuePair<string, ActionArgValue> text)
        {
            text = default;
            if (value == null || value.Source != TriggerValueSource.Constant || value.Type != TriggerValueType.String)
                return false;
            text = new KeyValuePair<string, ActionArgValue>(name, ActionArgValue.OfString(value.StringValue, name));
            return true;
        }

        internal static bool IsTypedActionValue(string actionType, string name, bool nested) =>
            !nested && string.Equals(actionType, "set_var", StringComparison.Ordinal) &&
            string.Equals(name, "value", StringComparison.Ordinal);

        private static void AddRejectedObjectDiagnostic(
            ICollection<TriggerAuthoringDiagnostic> diagnostics,
            string nodePath,
            string pathSuffix,
            string diagnosticCode,
            string diagnosticMessage,
            ISet<string> rejectedObjectRoots)
        {
            if (diagnostics == null) return;
            if (rejectedObjectRoots != null && !rejectedObjectRoots.Add(pathSuffix)) return;
            diagnostics.Add(new TriggerAuthoringDiagnostic(
                string.IsNullOrWhiteSpace(diagnosticCode) ? "TRG2080" : diagnosticCode,
                TriggerAuthoringDiagnosticSeverity.Error,
                (nodePath ?? string.Empty) + pathSuffix + ".source",
                string.IsNullOrWhiteSpace(diagnosticMessage)
                    ? "仅当 Object 值为常量字段容器时，Runtime Plan 导出才能读取其字段。"
                    : diagnosticMessage));
        }
    }
}
#endif

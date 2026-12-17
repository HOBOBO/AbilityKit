#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;


namespace AbilityKit.HFSM.Definition
{
    /// <summary>
    /// 读写规范化的运行时定义 JSON，不持久化 CLR 类型。
    /// 读取时拒绝重复项及未知或遗漏的属性，避免定义字段拼写错误被忽略。
    /// </summary>
    public static class DefinitionJson
    {
        /// <summary>
        /// 校验定义后输出规范化 JSON；定义无效时抛出定义校验异常，不修改传入定义。
        /// </summary>
        public static string Save(StateMachineDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            DefinitionValidator.ValidateOrThrow(definition);

            var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
            using (var writer = new JsonTextWriter(output)
            {
                Formatting = Formatting.Indented,
                Indentation = 2,
                IndentChar = ' ',
                StringEscapeHandling = StringEscapeHandling.EscapeNonAscii,
            })
            {
                writer.WriteStartObject();
                WriteValue(writer, "formatVersion", definition.FormatVersion);
                WriteValue(writer, "definitionId", definition.DefinitionId);
                WriteValue(writer, "rootMachineId", definition.RootMachineId);
                WriteParameters(writer, definition.Parameters);
                writer.WritePropertyName("machines");
                writer.WriteStartArray();
                foreach (var machine in definition.Machines.OrderBy(item => item.Id, StringComparer.Ordinal))
                {
                    WriteMachine(writer, machine);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return output.ToString();
        }

        /// <summary>
        /// 解析并校验定义；版本一按兼容规则读取后升级到当前版本。
        /// 结构错误附带 JSON 路径，语义校验错误附带问题列表。
        /// </summary>
        public static StateMachineDefinition Load(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            if (string.IsNullOrWhiteSpace(json))
                throw new DefinitionJsonException("$", "HFSM definition JSON is empty.");

            JToken token;
            try
            {
                token = JToken.Parse(json, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                    CommentHandling = CommentHandling.Ignore,
                    LineInfoHandling = LineInfoHandling.Load,
                });
            }
            catch (JsonException exception)
            {
                throw new DefinitionJsonException("$", exception.Message, exception);
            }

            var root = RequireObject(token, "$", "HFSM definition must be an object.");
            EnsureProperties(root, "$",
                new[] { "formatVersion", "definitionId", "rootMachineId", "machines" },
                new[] { "parameters" });

            var definition = new StateMachineDefinition
            {
                FormatVersion = ReadInt32(root, "formatVersion", "$"),
                DefinitionId = ReadString(root, "definitionId", "$"),
                RootMachineId = ReadString(root, "rootMachineId", "$"),
                Machines = new List<MachineDefinition>(),
                Parameters = ReadParameters(root),
            };

            var machines = ReadArray(root, "machines", "$");
            for (var index = 0; index < machines.Count; index++)
            {
                definition.Machines.Add(ReadMachine(
                    machines[index],
                    $"$.machines[{index}]",
                    definition.FormatVersion));
            }

            if (definition.FormatVersion == 1)
                definition.FormatVersion = StateMachineDefinition.CurrentFormatVersion;

            DefinitionValidator.ValidateOrThrow(definition);
            return definition;
        }

        private static List<StateMachineParameterDefinition> ReadParameters(JObject root)
        {
            var parameters = new List<StateMachineParameterDefinition>();
            if (root.Property("parameters", StringComparison.Ordinal) == null) return parameters;
            var array = ReadArray(root, "parameters", "$");
            for (var index = 0; index < array.Count; index++)
            {
                var path = $"$.parameters[{index}]";
                var item = RequireObject(array[index], path, "Parameter must be an object.");
                EnsureProperties(item, path, new[] { "id", "name", "defaultValue", "supportedOperations" }, new[] { "type" });
                var type = ReadParameterType(item, path);
                var defaultValue = ReadSingle(item, "defaultValue", path);
                if (type != StateMachineParameterType.Float &&
                    !StateMachineParameterDefinition.AcceptsValue(type, item["defaultValue"]!.Value<double>()))
                    throw new DefinitionJsonException($"{path}.defaultValue", $"Value is not representable as {type}.");
                var parameter = new StateMachineParameterDefinition
                {
                    Id = ReadInt32(item, "id", path),
                    Name = ReadString(item, "name", path),
                    Type = type,
                    DefaultValue = defaultValue,
                };
                var operations = ReadArray(item, "supportedOperations", path);
                for (var operationIndex = 0; operationIndex < operations.Count; operationIndex++)
                {
                    if (operations[operationIndex].Type != JTokenType.Integer)
                        throw new DefinitionJsonException($"{path}.supportedOperations[{operationIndex}]", "Expected an integer.");
                    parameter.SupportedOperations.Add(operations[operationIndex].Value<int>());
                }
                parameters.Add(parameter);
            }
            return parameters;
        }

        private static StateMachineParameterType ReadParameterType(JObject item, string path)
        {
            var token = item["type"];
            if (token == null) return StateMachineParameterType.Float;
            if (token.Type == JTokenType.String)
            {
                switch (token.Value<string>())
                {
                    case "Float": return StateMachineParameterType.Float;
                    case "Bool": return StateMachineParameterType.Bool;
                    case "Int": return StateMachineParameterType.Int;
                }
            }
            throw new DefinitionJsonException($"{path}.type", "Expected Float, Bool or Int.");
        }

        private static void WriteParameters(JsonWriter writer, List<StateMachineParameterDefinition> parameters)
        {
            writer.WritePropertyName("parameters");
            writer.WriteStartArray();
            foreach (var parameter in (parameters ?? new List<StateMachineParameterDefinition>()).OrderBy(item => item.Id))
            {
                writer.WriteStartObject();
                WriteValue(writer, "id", parameter.Id);
                WriteValue(writer, "name", parameter.Name);
                if (parameter.Type != StateMachineParameterType.Float)
                    WriteValue(writer, "type", parameter.Type.ToString());
                writer.WritePropertyName("defaultValue");
                writer.WriteValue(parameter.DefaultValue);
                writer.WritePropertyName("supportedOperations");
                writer.WriteStartArray();
                foreach (var operation in (parameter.SupportedOperations ?? new List<int>()).OrderBy(value => value))
                    writer.WriteValue(operation);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }

        private static void WriteMachine(JsonWriter writer, MachineDefinition machine)
        {
            writer.WriteStartObject();
            WriteValue(writer, "id", machine.Id);
            WriteValue(writer, "initialStateId", machine.InitialStateId);
            WriteValue(writer, "rememberLastState", machine.RememberLastState);
            writer.WritePropertyName("states");
            writer.WriteStartArray();
            foreach (var state in machine.States.OrderBy(item => item.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                WriteValue(writer, "id", state.Id);
                WriteValue(writer, "behaviorKey", state.BehaviorKey);
                WriteStringArray(writer, "logicEntryActionKeys", state.LogicEntryActionKeys);
                WriteStringArray(writer, "logicExitActionKeys", state.LogicExitActionKeys);
                WriteValue(writer, "childMachineId", state.ChildMachineId);
                WriteValue(writer, "requiresExitApproval", state.RequiresExitApproval);
                WriteValue(writer, "isGhostState", state.IsGhostState);
                writer.WritePropertyName("parallelBehaviorKeys");
                writer.WriteStartArray();
                foreach (var key in state.ParallelBehaviorKeys ?? new List<string>())
                    writer.WriteValue(key ?? string.Empty);
                writer.WriteEndArray();
                WriteValue(writer, "parallelExitPolicy", state.ParallelExitPolicy.ToString());
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WritePropertyName("transitions");
            writer.WriteStartArray();
            foreach (var transition in machine.Transitions.OrderBy(item => item, Comparer<TransitionDefinition>.Create(StateMachineDefinition.CompareTransitions)))
            {
                writer.WriteStartObject();
                WriteValue(writer, "id", transition.Id);
                WriteValue(writer, "fromAnyState", transition.FromAnyState);
                WriteValue(writer, "fromStateId", transition.FromStateId);
                WriteValue(writer, "toStateId", transition.ToStateId);
                WriteValue(writer, "triggerId", transition.TriggerId);
                WriteValue(writer, "conditionKey", transition.ConditionKey);
                WriteValue(writer, "actionKey", transition.ActionKey);
                WriteValue(writer, "priority", transition.Priority);
                WriteValue(writer, "forceImmediate", transition.ForceImmediate);
                WriteValue(writer, "exitMachine", transition.ExitMachine);
                WriteValue(writer, "minimumActiveDurationRaw", transition.MinimumActiveDurationRaw);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private static MachineDefinition ReadMachine(JToken token, string path, int formatVersion)
        {
            var item = RequireObject(token, path, "Machine must be an object.");
            EnsureProperties(item, path, "id", "initialStateId", "rememberLastState", "states", "transitions");
            var machine = new MachineDefinition
            {
                Id = ReadString(item, "id", path),
                InitialStateId = ReadString(item, "initialStateId", path),
                RememberLastState = ReadBoolean(item, "rememberLastState", path),
                States = new List<StateDefinition>(),
                Transitions = new List<TransitionDefinition>(),
            };

            var states = ReadArray(item, "states", path);
            for (var index = 0; index < states.Count; index++)
            {
                machine.States.Add(ReadState(states[index], $"{path}.states[{index}]", formatVersion));
            }

            var transitions = ReadArray(item, "transitions", path);
            for (var index = 0; index < transitions.Count; index++)
            {
                machine.Transitions.Add(ReadTransition(
                    transitions[index],
                    $"{path}.transitions[{index}]",
                    formatVersion));
            }

            return machine;
        }

        private static StateDefinition ReadState(JToken token, string path, int formatVersion)
        {
            var item = RequireObject(token, path, "State must be an object.");
            if (formatVersion == 1)
            {
                EnsureProperties(item, path,
                    new[] { "id", "behaviorKey", "childMachineId", "requiresExitApproval" },
                    new[] { "logicEntryActionKeys", "logicExitActionKeys" });
                var legacyState = new StateDefinition
                {
                    Id = ReadString(item, "id", path),
                    BehaviorKey = ReadString(item, "behaviorKey", path),
                    ChildMachineId = ReadString(item, "childMachineId", path),
                    RequiresExitApproval = ReadBoolean(item, "requiresExitApproval", path),
                };
                ReadOptionalStringArray(item, "logicEntryActionKeys", path, legacyState.LogicEntryActionKeys);
                ReadOptionalStringArray(item, "logicExitActionKeys", path, legacyState.LogicExitActionKeys);
                return legacyState;
            }

            EnsureProperties(item, path,
                new[] { "id", "behaviorKey", "childMachineId", "requiresExitApproval",
                    "isGhostState", "parallelBehaviorKeys", "parallelExitPolicy" },
                new[] { "logicEntryActionKeys", "logicExitActionKeys" });
            var state = new StateDefinition
            {
                Id = ReadString(item, "id", path),
                BehaviorKey = ReadString(item, "behaviorKey", path),
                ChildMachineId = ReadString(item, "childMachineId", path),
                RequiresExitApproval = ReadBoolean(item, "requiresExitApproval", path),
                IsGhostState = ReadBoolean(item, "isGhostState", path),
                ParallelExitPolicy = ReadParallelExitPolicy(item, "parallelExitPolicy", path),
            };
            var keys = ReadArray(item, "parallelBehaviorKeys", path);
            for (var index = 0; index < keys.Count; index++)
            {
                if (keys[index].Type != JTokenType.String)
                    throw new DefinitionJsonException($"{path}.parallelBehaviorKeys[{index}]", "Expected a string.");
                state.ParallelBehaviorKeys.Add(keys[index].Value<string>() ?? string.Empty);
            }
            ReadOptionalStringArray(item, "logicEntryActionKeys", path, state.LogicEntryActionKeys);
            ReadOptionalStringArray(item, "logicExitActionKeys", path, state.LogicExitActionKeys);
            return state;
        }

        private static TransitionDefinition ReadTransition(JToken token, string path, int formatVersion)
        {
            var item = RequireObject(token, path, "Transition must be an object.");
            var propertyNames = new List<string>
            {
                "id", "fromAnyState", "fromStateId", "toStateId", "triggerId",
                "conditionKey", "actionKey", "priority", "forceImmediate", "minimumActiveDurationRaw",
            };
            if (formatVersion != 1) propertyNames.Add("exitMachine");
            EnsureProperties(item, path, propertyNames.ToArray());
            return new TransitionDefinition
            {
                Id = ReadString(item, "id", path),
                FromAnyState = ReadBoolean(item, "fromAnyState", path),
                FromStateId = ReadString(item, "fromStateId", path),
                ToStateId = ReadString(item, "toStateId", path),
                TriggerId = ReadString(item, "triggerId", path),
                ConditionKey = ReadString(item, "conditionKey", path),
                ActionKey = ReadString(item, "actionKey", path),
                Priority = ReadInt32(item, "priority", path),
                ForceImmediate = ReadBoolean(item, "forceImmediate", path),
                ExitMachine = formatVersion != 1 && ReadBoolean(item, "exitMachine", path),
                MinimumActiveDurationRaw = ReadInt64(item, "minimumActiveDurationRaw", path),
            };
        }

        private static ParallelExitPolicy ReadParallelExitPolicy(JObject item, string name, string path)
        {
            var value = ReadString(item, name, path);
            if (Enum.TryParse(value, ignoreCase: false, out ParallelExitPolicy policy) &&
                Enum.IsDefined(typeof(ParallelExitPolicy), policy))
            {
                return policy;
            }

            throw new DefinitionJsonException($"{path}.{name}", $"Unknown parallel exit policy '{value}'.");
        }

        private static void EnsureProperties(JObject item, string path, params string[] allowedNames)
        {
            var allowed = new HashSet<string>(allowedNames, StringComparer.Ordinal);
            foreach (var property in item.Properties())
            {
                if (!allowed.Contains(property.Name))
                    throw new DefinitionJsonException($"{path}.{property.Name}", "Unknown property.");
            }

            for (var index = 0; index < allowedNames.Length; index++)
            {
                if (item.Property(allowedNames[index], StringComparison.Ordinal) == null)
                    throw new DefinitionJsonException($"{path}.{allowedNames[index]}", "Required property is missing.");
            }
        }

        private static JObject RequireObject(JToken token, string path, string message)
        {
            if (token is JObject item) return item;
            throw new DefinitionJsonException(path, message);
        }

        private static JArray ReadArray(JObject item, string name, string path)
        {
            var token = item[name];
            if (token is JArray array) return array;
            throw new DefinitionJsonException($"{path}.{name}", "Expected an array.");
        }

        private static void ReadOptionalStringArray(JObject item, string name, string path, List<string> values)
        {
            if (item.Property(name, StringComparison.Ordinal) == null) return;
            var array = ReadArray(item, name, path);
            for (var index = 0; index < array.Count; index++)
            {
                if (array[index].Type != JTokenType.String)
                    throw new DefinitionJsonException($"{path}.{name}[{index}]", "Expected a string.");
                values.Add(array[index].Value<string>() ?? string.Empty);
            }
        }

        private static void EnsureProperties(
            JObject item, string path, IReadOnlyCollection<string> requiredNames, IReadOnlyCollection<string> optionalNames)
        {
            var allowed = new HashSet<string>(requiredNames, StringComparer.Ordinal);
            allowed.UnionWith(optionalNames);
            foreach (var property in item.Properties())
                if (!allowed.Contains(property.Name))
                    throw new DefinitionJsonException($"{path}.{property.Name}", "Unknown property.");

            foreach (var name in requiredNames)
                if (item.Property(name, StringComparison.Ordinal) == null)
                    throw new DefinitionJsonException($"{path}.{name}", "Required property is missing.");
        }

        private static void WriteStringArray(JsonWriter writer, string name, List<string> values)
        {
            writer.WritePropertyName(name);
            writer.WriteStartArray();
            foreach (var value in values ?? new List<string>()) writer.WriteValue(value ?? string.Empty);
            writer.WriteEndArray();
        }

        private static string ReadString(JObject item, string name, string path)
        {
            var token = item[name];
            if (token?.Type == JTokenType.String) return token.Value<string>() ?? string.Empty;
            throw new DefinitionJsonException($"{path}.{name}", "Expected a string.");
        }

        private static bool ReadBoolean(JObject item, string name, string path)
        {
            var token = item[name];
            if (token?.Type == JTokenType.Boolean) return token.Value<bool>();
            throw new DefinitionJsonException($"{path}.{name}", "Expected a boolean.");
        }

        private static int ReadInt32(JObject item, string name, string path)
        {
            var value = ReadInt64(item, name, path);
            if (value < int.MinValue || value > int.MaxValue)
                throw new DefinitionJsonException($"{path}.{name}", "Integer is outside Int32 range.");
            return (int)value;
        }

        private static long ReadInt64(JObject item, string name, string path)
        {
            var token = item[name];
            if (token?.Type == JTokenType.Integer)
            {
                try
                {
                    return token.Value<long>();
                }
                catch (Exception exception) when (exception is OverflowException || exception is FormatException)
                {
                    throw new DefinitionJsonException($"{path}.{name}", "Integer is outside Int64 range.", exception);
                }
            }

            throw new DefinitionJsonException($"{path}.{name}", "Expected an integer.");
        }

        private static float ReadSingle(JObject item, string name, string path)
        {
            var token = item[name];
            if (token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float))
            {
                var value = token.Value<float>();
                if (!float.IsNaN(value) && !float.IsInfinity(value)) return value;
            }
            throw new DefinitionJsonException($"{path}.{name}", "Expected a finite number.");
        }

        private static void WriteValue(JsonWriter writer, string name, string value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value ?? string.Empty);
        }

        private static void WriteValue(JsonWriter writer, string name, bool value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value);
        }

        private static void WriteValue(JsonWriter writer, string name, int value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value);
        }

        private static void WriteValue(JsonWriter writer, string name, long value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value);
        }
    }
}

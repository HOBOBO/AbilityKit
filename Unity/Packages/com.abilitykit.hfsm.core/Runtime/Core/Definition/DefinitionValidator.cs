#nullable enable
using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Definition
{

    /// <summary>
    /// 校验状态机定义的版本、引用、条件字段和层级结构，不解析运行时工厂绑定。
    /// </summary>
    public static class DefinitionValidator
    {
        /// <summary>
        /// 收集定义校验问题并返回结果，不修改传入定义；空引用作为无效定义报告。
        /// </summary>
        public static ValidationResult Validate(StateMachineDefinition? definition)
        {
            var issues = new List<ValidationIssue>();
            if (definition == null)
            {
                Add(issues, "HFSM001", "$", "Definition is null.");
                return new ValidationResult(issues);
            }

            if (definition.FormatVersion != StateMachineDefinition.CurrentFormatVersion)
            {
                Add(issues, "HFSM002", "$.formatVersion",
                    $"Unsupported format version {definition.FormatVersion}; expected {StateMachineDefinition.CurrentFormatVersion}.");
            }

            if (string.IsNullOrWhiteSpace(definition.RootMachineId))
            {
                Add(issues, "HFSM003", "$.rootMachineId", "Root machine id is required.");
            }

            var machines = definition.Machines ?? new List<MachineDefinition>();
            var machinesById = new Dictionary<string, MachineDefinition>(StringComparer.Ordinal);
            for (var machineIndex = 0; machineIndex < machines.Count; machineIndex++)
            {
                var path = $"$.machines[{machineIndex}]";
                var machine = machines[machineIndex];
                if (machine == null)
                {
                    Add(issues, "HFSM004", path, "Machine is null.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(machine.Id))
                {
                    Add(issues, "HFSM005", path + ".id", "Machine id is required.");
                }
                else if (!machinesById.TryAdd(machine.Id, machine))
                {
                    Add(issues, "HFSM006", path + ".id", $"Duplicate machine id '{machine.Id}'.");
                }

                ValidateMachine(machine, path, definition.RootMachineId, issues);
            }

            if (!string.IsNullOrWhiteSpace(definition.RootMachineId) &&
                !machinesById.ContainsKey(definition.RootMachineId))
            {
                Add(issues, "HFSM007", "$.rootMachineId",
                    $"Root machine '{definition.RootMachineId}' does not exist.");
            }

            var parameterIds = new HashSet<int>();
            var parameters = definition.Parameters ?? new List<StateMachineParameterDefinition>();
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                var path = $"$.parameters[{parameterIndex}]";
                var parameter = parameters[parameterIndex];
                if (parameter == null)
                {
                    Add(issues, "HFSM080", path, "Parameter is null.");
                    continue;
                }
                if (parameter.Id <= 0)
                    Add(issues, "HFSM081", path + ".id", "Parameter id must be positive.");
                else if (!parameterIds.Add(parameter.Id))
                    Add(issues, "HFSM082", path + ".id", $"Duplicate parameter id '{parameter.Id}'.");
                if (string.IsNullOrWhiteSpace(parameter.Name))
                    Add(issues, "HFSM083", path + ".name", "Parameter name is required.");
                if (!Enum.IsDefined(typeof(StateMachineParameterType), parameter.Type))
                    Add(issues, "HFSM086", path + ".type", "Unsupported parameter type.");
                else if (!StateMachineParameterDefinition.AcceptsValue(parameter.Type, parameter.DefaultValue))
                    Add(issues, "HFSM084", path + ".defaultValue", $"Parameter default value is not representable as {parameter.Type}.");
                var operations = parameter.SupportedOperations ?? new List<int>();
                var seenOperations = new HashSet<int>();
                for (var operationIndex = 0; operationIndex < operations.Count; operationIndex++)
                    if (operations[operationIndex] < 0 || !seenOperations.Add(operations[operationIndex]))
                        Add(issues, "HFSM085", $"{path}.supportedOperations[{operationIndex}]",
                            "Supported operation must be non-negative and unique.");
            }

            ValidateHierarchy(definition, machinesById, issues);
            return new ValidationResult(issues);
        }

        /// <summary>
        /// 执行定义校验，发现问题时抛出携带问题列表的定义异常。
        /// </summary>
        public static void ValidateOrThrow(StateMachineDefinition? definition)
        {
            var result = Validate(definition);
            if (!result.IsValid) throw new DefinitionException(result.Issues);
        }

        private static void ValidateMachine(
            MachineDefinition machine,
            string machinePath,
            string rootMachineId,
            List<ValidationIssue> issues)
        {
            var states = machine.States ?? new List<StateDefinition>();
            var stateIds = new HashSet<string>(StringComparer.Ordinal);
            for (var stateIndex = 0; stateIndex < states.Count; stateIndex++)
            {
                var path = $"{machinePath}.states[{stateIndex}]";
                var state = states[stateIndex];
                if (state == null)
                {
                    Add(issues, "HFSM010", path, "State is null.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(state.Id))
                {
                    Add(issues, "HFSM011", path + ".id", "State id is required.");
                }
                else if (!stateIds.Add(state.Id))
                {
                    Add(issues, "HFSM012", path + ".id", $"Duplicate state id '{state.Id}'.");
                }

                var parallelKeys = state.ParallelBehaviorKeys ?? new List<string>();
                if (parallelKeys.Count > 0)
                {
                    if (!string.IsNullOrEmpty(state.BehaviorKey) || !string.IsNullOrEmpty(state.ChildMachineId))
                    {
                        Add(issues, "HFSM015", path + ".parallelBehaviorKeys",
                            "A parallel state cannot also define behaviorKey or childMachineId.");
                    }

                    var uniqueKeys = new HashSet<string>(StringComparer.Ordinal);
                    for (var keyIndex = 0; keyIndex < parallelKeys.Count; keyIndex++)
                    {
                        var key = parallelKeys[keyIndex];
                        if (string.IsNullOrWhiteSpace(key) || !uniqueKeys.Add(key))
                        {
                            Add(issues, "HFSM016", $"{path}.parallelBehaviorKeys[{keyIndex}]",
                                "Parallel behavior keys must be non-empty and unique.");
                        }
                    }
                }

                if (!Enum.IsDefined(typeof(ParallelExitPolicy), state.ParallelExitPolicy))
                {
                    Add(issues, "HFSM017", path + ".parallelExitPolicy",
                        $"Unknown parallel exit policy '{state.ParallelExitPolicy}'.");
                }
            }

            if (states.Count == 0)
            {
                Add(issues, "HFSM013", machinePath + ".states", "A machine must contain at least one state.");
            }

            if (string.IsNullOrWhiteSpace(machine.InitialStateId) || !stateIds.Contains(machine.InitialStateId))
            {
                Add(issues, "HFSM014", machinePath + ".initialStateId",
                    $"Initial state '{machine.InitialStateId}' does not exist in machine '{machine.Id}'.");
            }

            var transitionIds = new HashSet<string>(StringComparer.Ordinal);
            var transitions = machine.Transitions ?? new List<TransitionDefinition>();
            for (var transitionIndex = 0; transitionIndex < transitions.Count; transitionIndex++)
            {
                var path = $"{machinePath}.transitions[{transitionIndex}]";
                var transition = transitions[transitionIndex];
                if (transition == null)
                {
                    Add(issues, "HFSM020", path, "Transition is null.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(transition.Id))
                {
                    Add(issues, "HFSM021", path + ".id", "Transition id is required.");
                }
                else if (!transitionIds.Add(transition.Id))
                {
                    Add(issues, "HFSM022", path + ".id", $"Duplicate transition id '{transition.Id}'.");
                }

                if (!transition.FromAnyState &&
                    (string.IsNullOrWhiteSpace(transition.FromStateId) || !stateIds.Contains(transition.FromStateId)))
                {
                    Add(issues, "HFSM023", path + ".fromStateId",
                        $"Source state '{transition.FromStateId}' does not exist in machine '{machine.Id}'.");
                }

                if (transition.ExitMachine)
                {
                    if (!string.IsNullOrEmpty(transition.ToStateId))
                    {
                        Add(issues, "HFSM026", path + ".toStateId",
                            "An exit transition cannot define a target state.");
                    }

                    if (string.Equals(machine.Id, rootMachineId, StringComparison.Ordinal))
                    {
                        Add(issues, "HFSM027", path,
                            "The root machine cannot contain exit transitions.");
                    }
                }
                else if (string.IsNullOrWhiteSpace(transition.ToStateId) || !stateIds.Contains(transition.ToStateId))
                {
                    Add(issues, "HFSM024", path + ".toStateId",
                        $"Target state '{transition.ToStateId}' does not exist in machine '{machine.Id}'.");
                }

                if (transition.MinimumActiveDurationRaw < 0)
                {
                    Add(issues, "HFSM025", path + ".minimumActiveDurationRaw",
                        "Minimum active duration cannot be negative.");
                }
            }
        }

        private static void ValidateHierarchy(
            StateMachineDefinition definition,
            Dictionary<string, MachineDefinition> machinesById,
            List<ValidationIssue> issues)
        {
            var parentByMachine = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var machinePair in machinesById)
            {
                var states = machinePair.Value.States ?? new List<StateDefinition>();
                for (var stateIndex = 0; stateIndex < states.Count; stateIndex++)
                {
                    var state = states[stateIndex];
                    if (state == null || string.IsNullOrWhiteSpace(state.ChildMachineId)) continue;

                    var path = $"$.machines['{machinePair.Key}'].states[{stateIndex}].childMachineId";
                    if (!machinesById.ContainsKey(state.ChildMachineId))
                    {
                        Add(issues, "HFSM030", path,
                            $"Child machine '{state.ChildMachineId}' does not exist.");
                        continue;
                    }

                    if (string.Equals(state.ChildMachineId, definition.RootMachineId, StringComparison.Ordinal))
                    {
                        Add(issues, "HFSM031", path, "The root machine cannot be nested under a state.");
                    }

                    if (parentByMachine.TryGetValue(state.ChildMachineId, out var existingParent))
                    {
                        Add(issues, "HFSM032", path,
                            $"Child machine '{state.ChildMachineId}' already belongs to '{existingParent}'.");
                    }
                    else
                    {
                        parentByMachine[state.ChildMachineId] = $"{machinePair.Key}/{state.Id}";
                    }
                }
            }

            if (!machinesById.ContainsKey(definition.RootMachineId)) return;

            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            Visit(definition.RootMachineId, machinesById, visiting, visited, issues);
            foreach (var machineId in machinesById.Keys)
            {
                if (!visited.Contains(machineId))
                {
                    Add(issues, "HFSM034", $"$.machines['{machineId}']",
                        $"Machine '{machineId}' is unreachable from root '{definition.RootMachineId}'.");
                }
            }
        }

        private static void Visit(
            string machineId,
            Dictionary<string, MachineDefinition> machinesById,
            HashSet<string> visiting,
            HashSet<string> visited,
            List<ValidationIssue> issues)
        {
            if (visited.Contains(machineId)) return;
            if (!visiting.Add(machineId))
            {
                Add(issues, "HFSM033", $"$.machines['{machineId}']", "Machine hierarchy contains a cycle.");
                return;
            }

            var states = machinesById[machineId].States ?? new List<StateDefinition>();
            for (var index = 0; index < states.Count; index++)
            {
                var childId = states[index]?.ChildMachineId;
                if (!string.IsNullOrWhiteSpace(childId) && machinesById.ContainsKey(childId))
                {
                    Visit(childId, machinesById, visiting, visited, issues);
                }
            }

            visiting.Remove(machineId);
            visited.Add(machineId);
        }

        private static void Add(List<ValidationIssue> issues, string code, string path, string message)
        {
            issues.Add(new ValidationIssue(code, path, message));
        }
    }
}

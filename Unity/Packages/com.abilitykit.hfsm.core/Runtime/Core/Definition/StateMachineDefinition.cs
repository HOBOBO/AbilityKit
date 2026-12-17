#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;


namespace AbilityKit.HFSM.Definition
{
    /// <summary>
    /// 不依赖 Unity 的可序列化状态机定义，不存放编辑器布局或 CLR 类型名称。
    /// 运行时快照使用语义哈希校验定义是否匹配。
    /// </summary>
    public sealed class StateMachineDefinition
    {
        /// <summary>
        /// 运行时校验当前接受的定义格式版本。
        /// </summary>
        public const int CurrentFormatVersion = 2;

        /// <summary>
        /// 参与定义语义哈希的标识，不替代根机器标识。
        /// </summary>
        public string DefinitionId { get; set; } = string.Empty;

        /// <summary>
        /// 定义格式版本；新建定义默认采用当前版本。
        /// </summary>
        public int FormatVersion { get; set; } = CurrentFormatVersion;

        /// <summary>
        /// 根机器标识，初始化从此机器进入。
        /// </summary>
        public string RootMachineId { get; set; } = string.Empty;

        /// <summary>
        /// 状态机定义内的机器列表，包含根机器和嵌套机器。
        /// </summary>
        public List<MachineDefinition> Machines { get; set; } = new List<MachineDefinition>();

        /// <summary>
        /// 参数声明列表；参数值的存储和驱动由宿主负责。
        /// </summary>
        public List<StateMachineParameterDefinition> Parameters { get; set; } =
            new List<StateMachineParameterDefinition>();

        /// <summary>
        /// 计算定义的稳定语义哈希。机器、状态、转换与参数按各自规则排序后参与计算；状态动作和并行行为的顺序保留。
        /// </summary>
        public long ComputeDefinitionHash()
        {
            var hash = DeterministicHash.Combine(DeterministicHash.OffsetBasis, (long)FormatVersion);
            hash = DeterministicHash.Combine(hash, HashString(DefinitionId));
            hash = DeterministicHash.Combine(hash, HashString(RootMachineId));

            var parameters = new List<StateMachineParameterDefinition>(
                Parameters ?? new List<StateMachineParameterDefinition>());
            parameters.Sort((left, right) => left.Id.CompareTo(right.Id));
            hash = DeterministicHash.Combine(hash, (long)parameters.Count);
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                var parameter = parameters[parameterIndex];
                if (parameter == null)
                {
                    hash = DeterministicHash.Combine(hash, -1L);
                    continue;
                }

                hash = DeterministicHash.Combine(hash, (long)parameter.Id);
                hash = DeterministicHash.Combine(hash, HashString(parameter.Name));
                hash = DeterministicHash.Combine(hash, (long)BitConverter.SingleToInt32Bits(parameter.DefaultValue));
                if (parameter.Type != StateMachineParameterType.Float)
                    hash = DeterministicHash.Combine(hash, -(long)parameter.Type);
                var operations = new List<int>(parameter.SupportedOperations ?? new List<int>());
                operations.Sort();
                hash = DeterministicHash.Combine(hash, (long)operations.Count);
                for (var operationIndex = 0; operationIndex < operations.Count; operationIndex++)
                    hash = DeterministicHash.Combine(hash, (long)operations[operationIndex]);
            }

            var machines = new List<MachineDefinition>(Machines ?? new List<MachineDefinition>());
            machines.Sort((left, right) => string.CompareOrdinal(left?.Id, right?.Id));
            for (var machineIndex = 0; machineIndex < machines.Count; machineIndex++)
            {
                var machine = machines[machineIndex];
                if (machine == null)
                {
                    hash = DeterministicHash.Combine(hash, -1L);
                    continue;
                }

                hash = DeterministicHash.Combine(hash, HashString(machine.Id));
                hash = DeterministicHash.Combine(hash, HashString(machine.InitialStateId));
                hash = DeterministicHash.Combine(hash, machine.RememberLastState ? 1L : 0L);

                var states = new List<StateDefinition>(machine.States ?? new List<StateDefinition>());
                states.Sort((left, right) => string.CompareOrdinal(left?.Id, right?.Id));
                hash = DeterministicHash.Combine(hash, (long)states.Count);
                for (var stateIndex = 0; stateIndex < states.Count; stateIndex++)
                {
                    var state = states[stateIndex];
                    if (state == null)
                    {
                        hash = DeterministicHash.Combine(hash, -1L);
                        continue;
                    }

                    hash = DeterministicHash.Combine(hash, HashString(state.Id));
                    hash = DeterministicHash.Combine(hash, HashString(state.BehaviorKey));
                    var entryActions = state.LogicEntryActionKeys ?? new List<string>();
                    hash = DeterministicHash.Combine(hash, (long)entryActions.Count);
                    for (var actionIndex = 0; actionIndex < entryActions.Count; actionIndex++)
                        hash = DeterministicHash.Combine(hash, HashString(entryActions[actionIndex]));
                    var exitActions = state.LogicExitActionKeys ?? new List<string>();
                    hash = DeterministicHash.Combine(hash, (long)exitActions.Count);
                    for (var actionIndex = 0; actionIndex < exitActions.Count; actionIndex++)
                        hash = DeterministicHash.Combine(hash, HashString(exitActions[actionIndex]));
                    hash = DeterministicHash.Combine(hash, HashString(state.ChildMachineId));
                    hash = DeterministicHash.Combine(hash, state.RequiresExitApproval ? 1L : 0L);
                    hash = DeterministicHash.Combine(hash, state.IsGhostState ? 1L : 0L);
                    var parallelKeys = state.ParallelBehaviorKeys ?? new List<string>();
                    hash = DeterministicHash.Combine(hash, (long)parallelKeys.Count);
                    for (var keyIndex = 0; keyIndex < parallelKeys.Count; keyIndex++)
                        hash = DeterministicHash.Combine(hash, HashString(parallelKeys[keyIndex]));
                    hash = DeterministicHash.Combine(hash, (long)state.ParallelExitPolicy);
                }

                var transitions = new List<TransitionDefinition>(
                    machine.Transitions ?? new List<TransitionDefinition>());
                transitions.Sort(CompareTransitions);
                hash = DeterministicHash.Combine(hash, (long)transitions.Count);
                for (var transitionIndex = 0; transitionIndex < transitions.Count; transitionIndex++)
                {
                    var transition = transitions[transitionIndex];
                    if (transition == null)
                    {
                        hash = DeterministicHash.Combine(hash, -1L);
                        continue;
                    }

                    hash = DeterministicHash.Combine(hash, HashString(transition.Id));
                    hash = DeterministicHash.Combine(hash, transition.FromAnyState ? 1L : 0L);
                    hash = DeterministicHash.Combine(hash, HashString(transition.FromStateId));
                    hash = DeterministicHash.Combine(hash, HashString(transition.ToStateId));
                    hash = DeterministicHash.Combine(hash, HashString(transition.TriggerId));
                    hash = DeterministicHash.Combine(hash, HashString(transition.ConditionKey));
                    hash = DeterministicHash.Combine(hash, HashString(transition.ActionKey));
                    hash = DeterministicHash.Combine(hash, (long)transition.Priority);
                    hash = DeterministicHash.Combine(hash, transition.ForceImmediate ? 1L : 0L);
                    hash = DeterministicHash.Combine(hash, transition.ExitMachine ? 1L : 0L);
                    hash = DeterministicHash.Combine(hash, transition.MinimumActiveDurationRaw);
                }
            }

            return hash;
        }

        internal static int CompareTransitions(TransitionDefinition? left, TransitionDefinition? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left == null) return 1;
            if (right == null) return -1;

            var priority = right.Priority.CompareTo(left.Priority);
            return priority != 0 ? priority : string.CompareOrdinal(left.Id, right.Id);
        }

        internal static long HashString(string? value)
        {
            var hash = DeterministicHash.OffsetBasis;
            var text = value ?? string.Empty;
            for (var index = 0; index < text.Length; index++)
            {
                hash = DeterministicHash.Combine(hash, (long)text[index]);
            }

            return hash;
        }
    }

    /// <summary>
    /// 可移植定义的参数值类型；不包含事件或一次性触发器。
    /// </summary>
    public enum StateMachineParameterType
    {
        /// <summary>
        /// 有限单精度浮点数，兼容未显式声明类型的定义。
        /// </summary>
        Float = 0,
        /// <summary>
        /// 使用数值 0 或 1 表示布尔值。
        /// </summary>
        Bool = 1,
        /// <summary>
        /// 单精度可连续精确表示范围内的整数。
        /// </summary>
        Int = 2,
    }

    /// <summary>
    /// 描述由宿主管理的状态机参数及其有效值类型、默认值与操作信息。
    /// </summary>
    public sealed class StateMachineParameterDefinition
    {
        /// <summary>
        /// 参数的正整数标识，在当前定义内唯一。
        /// </summary>
        public int Id { get; set; }
        /// <summary>
        /// 声明的参数名称，不可为空白并参与定义哈希。
        /// </summary>
        public string Name { get; set; } = string.Empty;
        /// <summary>
        /// 不声明类型时沿用旧浮点参数契约。
        /// </summary>
        public StateMachineParameterType Type { get; set; }
        /// <summary>
        /// 以单精度数值保存声明默认值；必须能用声明的参数类型表示。
        /// </summary>
        public float DefaultValue { get; set; }
        /// <summary>
        /// 调用方使用的操作编号列表；定义校验要求编号非负且不重复。
        /// </summary>
        public List<int> SupportedOperations { get; set; } = new List<int>();

        /// <summary>
        /// 检查参数值能否以声明类型无损表示；整数限定在单精度可连续精确表示的范围内。
        /// </summary>
        public static bool AcceptsValue(StateMachineParameterType type, double value)
        {
            switch (type)
            {
                case StateMachineParameterType.Float: return !float.IsNaN((float)value) && !float.IsInfinity((float)value);
                case StateMachineParameterType.Bool: return value == 0 || value == 1;
                case StateMachineParameterType.Int: return value >= -16777216 && value <= 16777216 && Math.Truncate(value) == value;
                default: return false;
            }
        }

        /// <summary>
        /// 检查声明类型支持的参数比较；布尔参数仅支持等于或不等于。
        /// </summary>
        public static bool AcceptsComparison(StateMachineParameterType type, string comparison) =>
            (type == StateMachineParameterType.Bool || type == StateMachineParameterType.Int || type == StateMachineParameterType.Float) &&
            (comparison == "eq" || comparison == "ne" || (type != StateMachineParameterType.Bool &&
                (comparison == "lt" || comparison == "le" || comparison == "gt" || comparison == "ge")));
    }
}

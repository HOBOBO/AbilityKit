using System;
using System.Linq;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.StateSync
{
    /// <summary>
    /// 有限角色状态机的 v5 信封。既有执行域保留自己的版本和预算，
    /// 角色纯值域与其共享 512KiB 总预算，禁止递归信封或缺域降级。
    /// </summary>
    public static class MobaSkillRecoveryCharacterCodec
    {
        /// <summary>
        /// 独立协议身份、版本及角色状态预算。
        /// </summary>
        public const int OpCode = 4027, Version = 5, MaxMachines = 16, MaxStates = 64, MaxStatePayload = 2048;

        /// <summary>
        /// 写出独立值副本，并执行与接收侧相同的布局和大小检查。
        /// </summary>
        public static byte[] Encode(in MobaSkillRecoveryPayloadV5 value)
        {
            ValidateValues(in value);
            var bytes = MemoryPackSerializer.Serialize(value);
            Decode(bytes);
            return bytes;
        }

        /// <summary>
        /// 分配集合前逐项限制长度；嵌套基线只允许现有 v1 至 v4。
        /// 领域定义、同刻身份和跨域关系由恢复适配器校验。
        /// </summary>
        public static MobaSkillRecoveryPayloadV5 Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 5 || bytes.Length > MobaSkillRecoveryCodec.MaxBytes)
                throw new ArgumentException("Invalid character recovery length.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                MobaSkillRecoveryCodec.Header(ref reader, 3);
                if (reader.ReadValue<int>() != Version) throw new ArgumentException("Unsupported character recovery version.");
                var length = MobaSkillRecoveryCodec.Count(ref reader, MobaSkillRecoveryCodec.MaxBytes);
                reader.Advance(length);
                var count = MobaSkillRecoveryCodec.Count(ref reader, MobaSkillRecoveryCodec.MaxRoles);
                for (var index = 0; index < count; index++) InspectCharacter(ref reader);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing character recovery data.");
            }
            finally { reader.Dispose(); }
            var value = MemoryPackSerializer.Deserialize<MobaSkillRecoveryPayloadV5>(bytes);
            ValidateValues(in value);
            switch (MobaSkillRecoveryMotionCodec.ReadVersion(value.Baseline))
            {
                case 1: MobaSkillRecoveryCodec.Decode(value.Baseline); break;
                case 2: MobaSkillRecoveryMotionCodec.Decode(value.Baseline); break;
                case 3: MobaSkillRecoveryExecutionCodec.Decode(value.Baseline); break;
                case 4: MobaSkillRecoveryMovementCodec.Decode(value.Baseline); break;
                default: throw new ArgumentException("Recursive or unknown character baseline.");
            }
            return value;
        }

        private static void ValidateValues(in MobaSkillRecoveryPayloadV5 value)
        {
            if (value.Version != Version || value.Baseline == null || value.Baseline.Length < 5 ||
                value.Baseline.Length > MobaSkillRecoveryCodec.MaxBytes || value.Characters == null ||
                value.Characters.Length == 0 || value.Characters.Length > MobaSkillRecoveryCodec.MaxRoles ||
                value.Characters.Select(item => item.ActorId).Distinct().Count() != value.Characters.Length)
                throw new ArgumentException("Incomplete character recovery envelope.");
            foreach (var item in value.Characters)
            {
                if (item.ActorId <= 0 || item.EntityVersion < 0 || item.Machines == null ||
                    item.Machines.Length == 0 || item.Machines.Length > MaxMachines || item.States == null ||
                    item.States.Length > MaxStates)
                    throw new ArgumentException("Incomplete character recovery values.");
                /* 本地编码同样先限制文本，避免先为超限值分配序列化缓冲区。 */
                RequireText(item.BindingsFingerprint, 128);
                RequireText(item.AimScope, 128);
                RequireText(item.Action.Path, 1024);
                RequireText(item.Mode.ModeId, 128);
                foreach (var machine in item.Machines)
                {
                    RequireText(machine.MachineId, 128);
                    RequireText(machine.ActiveStateId, 128);
                    RequireText(machine.RememberedStateId, 128);
                    RequireText(machine.PendingTransitionId, 128);
                    RequireText(machine.PendingTriggerId, 128);
                }
                foreach (var state in item.States)
                {
                    RequireText(state.MachineId, 128);
                    RequireText(state.StateId, 128);
                    RequireText(state.Payload, MaxStatePayload);
                }
            }
        }

        private static void RequireText(string value, int maximum)
        {
            if (value != null && value.Length > maximum)
                throw new ArgumentException("Character recovery text budget exceeded.");
        }

        private static void InspectCharacter(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 23);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<bool>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            var machines = MobaSkillRecoveryCodec.Count(ref reader, MaxMachines);
            for (var index = 0; index < machines; index++) InspectHfsmMachine(ref reader);
            var states = MobaSkillRecoveryCodec.Count(ref reader, MaxStates);
            for (var index = 0; index < states; index++) InspectHfsmState(ref reader);
            InspectHfsmAction(ref reader);
            InspectHfsmFacts(ref reader);
            InspectHfsmMode(ref reader);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            reader.ReadValue<long>();
            reader.ReadValue<uint>();
            reader.ReadValue<bool>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
        }

        private static void InspectHfsmMachine(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 6);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            reader.ReadValue<long>();
        }

        private static void InspectHfsmState(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 4);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            reader.ReadValue<int>();
            MobaSkillRecoveryExecutionCodec.Text(ref reader, MaxStatePayload);
        }

        private static void InspectHfsmAction(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 6);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 1024);
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
        }

        private static void InspectHfsmFacts(ref MemoryPackReader reader)
        {
            /* 纯非托管值由 MemoryPack 按完整结构布局写入，不含对象头。 */
            reader.ReadValue<MobaSkillRecoveryHfsmFacts>();
        }

        private static void InspectHfsmMode(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 10);
            MobaSkillRecoveryExecutionCodec.Text(ref reader, 128);
            reader.ReadValue<long>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
        }

    }
}

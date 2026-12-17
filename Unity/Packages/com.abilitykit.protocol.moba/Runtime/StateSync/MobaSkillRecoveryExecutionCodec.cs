using System;
using System.Linq;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.StateSync
{
    /// <summary>
    /// 有限技能执行状态的独立网络版本。领域依赖与恢复资格由原 MOBA 所有者预检，
    /// 此边界先检查字节、集合及文本预算，再构造对象；不复用本地持久化 codec。
    /// </summary>
    public static class MobaSkillRecoveryExecutionCodec
    {
        /// <summary>
        /// 独立目录身份及首批有界恢复预算。
        /// </summary>
        public const int OpCode = 4025, Version = 3, MaxBuffs = 8, MaxContinuous = 11;

        /// <summary>
        /// 编码前按解码同等预算检查，避免发送端产出无法恢复的截面。
        /// </summary>
        public static byte[] Encode(in MobaSkillRecoveryPayloadV3 value)
        {
            var bytes = MemoryPackSerializer.Serialize(value);
            Decode(bytes);
            return bytes;
        }

        /// <summary>
        /// 未知布局、超预算、截断及尾随字节均拒绝，不退化为空活动域。
        /// </summary>
        public static MobaSkillRecoveryPayloadV3 Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 5 || bytes.Length > MobaSkillRecoveryCodec.MaxBytes)
                throw new ArgumentException("Invalid execution recovery length.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                InspectPayloadV3(ref reader);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing execution recovery data.");
            }
            finally { reader.Dispose(); }
            var value = MemoryPackSerializer.Deserialize<MobaSkillRecoveryPayloadV3>(bytes);
            ValidateValues(in value);
            return value;
        }

        internal static void ValidateValues(in MobaSkillRecoveryPayloadV3 value)
        {
            if (value.Version != Version || value.Motion.Version != MobaSkillRecoveryMotionCodec.Version)
                throw new ArgumentException("Unsupported execution recovery version.");
            MobaSkillRecoveryCodec.Validate(in value.Motion.Baseline);
            foreach (var runner in value.Runners)
            {
                if (!Finite(runner.StartTime) || !Finite(runner.AimX) || !Finite(runner.AimY) ||
                    !Finite(runner.AimZ) || !Finite(runner.DirectionX) || !Finite(runner.DirectionY) ||
                    !Finite(runner.DirectionZ) || runner.SharedData.Select(item => item.Key).Distinct().Count() != runner.SharedData.Length)
                    throw new ArgumentException("Invalid runner values.");
                foreach (var item in runner.SharedData)
                    if (string.IsNullOrEmpty(item.Key) || item.Kind > 8 || !Finite(item.Number) ||
                        !Finite(item.VectorX) || !Finite(item.VectorY) || !Finite(item.VectorZ))
                        throw new ArgumentException("Invalid shared value.");
                for (var index = 0; index < runner.Phases.Length; index++)
                {
                    var phase = runner.Phases[index];
                    if (phase.Kind < 1 || phase.Kind > 5 || phase.ParentIndex < -1 || phase.ParentIndex >= index ||
                        phase.Numbers.Any(number => !Finite(number))) throw new ArgumentException("Invalid phase values.");
                    var depth = 1; var parent = phase.ParentIndex;
                    while (parent >= 0)
                    {
                        if (++depth > 8) throw new ArgumentException("Phase depth budget exceeded.");
                        parent = runner.Phases[parent].ParentIndex;
                    }
                }
            }

        }

        internal static void Text(ref MemoryPackReader reader, int maximum)
        {
            var inspect = reader;
            var length = inspect.ReadUnmanaged<int>();
            if (length == -1 || length == 0) { reader.ReadString(); return; }
            if (length > 0)
            {
                if (length > maximum || (long)length * 2 > inspect.Remaining) throw new ArgumentException("Text budget exceeded.");
            }
            else
            {
                var bytes = ~length; var characters = inspect.ReadUnmanaged<int>();
                if (characters < 0 || characters > maximum || bytes < 0 || bytes > maximum * 4 || bytes > inspect.Remaining)
                    throw new ArgumentException("Text budget exceeded.");
            }
            var text = reader.ReadString();
            if (text == null || text.Length > maximum) throw new ArgumentException("Text budget exceeded.");
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static void InspectSharedValue(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 12);
            Text(ref reader, 128);
            reader.ReadValue<byte>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<double>();
            Text(ref reader, 1024);
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
        }

        private static void InspectPhase(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 7);
            Text(ref reader, 128);
            reader.ReadValue<int>();
            reader.ReadValue<bool>();
            reader.ReadValue<int>();
            var integers = MobaSkillRecoveryCodec.Count(ref reader, 16);
            for (var index = 0; index < integers; index++) reader.ReadValue<int>();
            var longs = MobaSkillRecoveryCodec.Count(ref reader, 16);
            for (var index = 0; index < longs; index++) reader.ReadValue<long>();
            var numbers = MobaSkillRecoveryCodec.Count(ref reader, 16);
            for (var index = 0; index < numbers; index++) reader.ReadValue<double>();
        }

        private static void InspectRunner(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 53);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            Text(ref reader, 1024);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<bool>();
            reader.ReadValue<bool>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<bool>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<int>();
            reader.ReadValue<bool>();
            reader.ReadValue<int>();
            Text(ref reader, 1024);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<bool>();
            reader.ReadValue<bool>();
            reader.ReadValue<float>();
            var sharedData = MobaSkillRecoveryCodec.Count(ref reader, 32);
            for (var index = 0; index < sharedData; index++) InspectSharedValue(ref reader);
            reader.ReadValue<int>();
            Text(ref reader, 128);
            reader.ReadValue<int>();
            reader.ReadValue<bool>();
            reader.ReadValue<bool>();
            reader.ReadValue<bool>();
            var phases = MobaSkillRecoveryCodec.Count(ref reader, 64);
            for (var index = 0; index < phases; index++) InspectPhase(ref reader);
            Text(ref reader, 128);
            reader.ReadValue<int>(); reader.ReadValue<int>();
            reader.ReadValue<long>(); reader.ReadValue<int>();
        }

        private static void InspectTimedBuff(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 18);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<float>();
            reader.ReadValue<float>();
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<long>();
            reader.ReadValue<long>();
            reader.ReadValue<MobaSkillRecoveryOrigin>();
            MobaSkillRecoveryMotionCodec.InspectOrigin(ref reader);
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            reader.ReadValue<long>();
            reader.ReadValue<long>();
            reader.ReadValue<long>();
            reader.ReadValue<int>();
            Text(ref reader, 128);
        }

        private static void InspectBuffHud(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 3);
            Text(ref reader, 128);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
        }

        private static void InspectContinuousMember(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 5);
            reader.ReadValue<int>();
            reader.ReadValue<int>();
            Text(ref reader, 128);
            reader.ReadValue<long>();
            reader.ReadValue<long>();
        }

        internal static void InspectPayloadV3(ref MemoryPackReader reader, bool movement = false)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 13);
            reader.ReadValue<int>();
            MobaSkillRecoveryMotionCodec.InspectPayload(ref reader, movement);
            var runtimes = MobaSkillRecoveryCodec.Count(ref reader, 1);
            for (var index = 0; index < runtimes; index++) InspectRuntime(ref reader);
            var retains = MobaSkillRecoveryCodec.Count(ref reader, 8);
            for (var index = 0; index < retains; index++) reader.ReadValue<MobaSkillRecoveryRetain>();
            var transactions = MobaSkillRecoveryCodec.Count(ref reader, 1);
            for (var index = 0; index < transactions; index++) reader.ReadValue<MobaSkillRecoveryTransaction>();
            var sequences = MobaSkillRecoveryCodec.Count(ref reader, 2);
            for (var index = 0; index < sequences; index++) reader.ReadValue<MobaSkillRecoverySequence>();
            var runners = MobaSkillRecoveryCodec.Count(ref reader, 1);
            for (var index = 0; index < runners; index++) InspectRunner(ref reader);
            var buffs = MobaSkillRecoveryCodec.Count(ref reader, 8);
            for (var index = 0; index < buffs; index++) InspectTimedBuff(ref reader);
            var buffContextIds = MobaSkillRecoveryCodec.Count(ref reader, 8);
            for (var index = 0; index < buffContextIds; index++) reader.ReadValue<long>();
            reader.ReadValue<long>();
            var hud = MobaSkillRecoveryCodec.Count(ref reader, 8);
            for (var index = 0; index < hud; index++) InspectBuffHud(ref reader);
            var continuous = MobaSkillRecoveryCodec.Count(ref reader, 11);
            for (var index = 0; index < continuous; index++) InspectContinuousMember(ref reader);
            var receipts = MobaSkillRecoveryCodec.Count(ref reader, 32);
            for (var index = 0; index < receipts; index++) reader.ReadValue<MobaSkillRecoveryReceipt>();
        }

        private static void InspectRuntime(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 23);
            reader.ReadValue<long>(); reader.ReadValue<int>(); reader.ReadValue<long>();
            for (var i = 0; i < 6; i++) reader.ReadValue<int>();
            for (var i = 0; i < 6; i++) reader.ReadValue<float>();
            reader.ReadValue<int>();
            for (var i = 0; i < 3; i++) reader.ReadValue<bool>();
            for (var i = 0; i < 3; i++) reader.ReadValue<int>();
            var count = MobaSkillRecoveryCodec.Count(ref reader, 32);
            for (var i = 0; i < count; i++)
            {
                MobaSkillRecoveryCodec.Header(ref reader, 13);
                reader.ReadValue<int>(); Text(ref reader, 128);
                for (var field = 0; field < 3; field++) reader.ReadValue<int>();
                reader.ReadValue<bool>(); reader.ReadValue<int>(); reader.ReadValue<long>();
                reader.ReadValue<double>(); Text(ref reader, 1024);
                for (var field = 0; field < 3; field++) reader.ReadValue<float>();
            }
        }
    }
}

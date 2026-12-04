using System;
using System.Buffers.Binary;

namespace AbilityKit.Protocol.Moba
{
    /// <summary>
    /// GM 可设置的当前资源种类。数值属于协议，不引用玩法组件枚举。
    /// </summary>
    public enum MobaGmResource : byte
    {
        /// <summary>
        /// 当前生命，设置时不产生伤害或治疗事件。
        /// </summary>
        Hp = 1,
        /// <summary>
        /// 当前法力。
        /// </summary>
        Mana = 2,
        /// <summary>
        /// 当前怒气。
        /// </summary>
        Rage = 3
    }

    /// <summary>
    /// 定长、小端、显式版本的 GM 输入载荷；严格拒绝未知版本、尾随数据与非有限坐标。
    /// 资源使用 Q32.32 原始整数，避免跨端重复浮点转换。
    /// </summary>
    public static class MobaGmInputCodec
    {
        /// <summary>
        /// 编码无参数的自身技能冷却重置请求，目标只由执行帧的玩家绑定决定。
        /// </summary>
        public static byte[] SerializeResetCooldowns() => new byte[] { 1 };

        /// <summary>
        /// 严格校验冷却重置版本和长度，拒绝任何附加参数。
        /// </summary>
        public static bool TryReadResetCooldowns(byte[] bytes, out string error)
        {
            error = bytes != null && bytes.Length == 1 && bytes[0] == 1
                ? null : "Invalid GM cooldown reset payload.";
            return error == null;
        }

        /// <summary>
        /// 编码位置设置请求，目标由执行帧的提交玩家绑定决定。
        /// </summary>
        public static byte[] SerializePosition(float x, float y, float z)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z)) throw new ArgumentOutOfRangeException(nameof(x));
            var bytes = new byte[13];
            bytes[0] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), BitConverter.SingleToInt32Bits(x));
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(5), BitConverter.SingleToInt32Bits(y));
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(9), BitConverter.SingleToInt32Bits(z));
            return bytes;
        }

        /// <summary>
        /// 解码位置，不修改世界。
        /// </summary>
        public static bool TryReadPosition(byte[] bytes, out float x, out float y, out float z, out string error)
        {
            x = y = z = 0;
            error = "Invalid GM position payload.";
            if (bytes == null || bytes.Length != 13 || bytes[0] != 1) return false;
            x = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(1)));
            y = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(5)));
            z = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(9)));
            if (!Finite(x) || !Finite(y) || !Finite(z)) return false;
            error = null;
            return true;
        }

        /// <summary>
        /// 编码非负资源原始值；实时上限及存活资格由世界执行端校验。
        /// </summary>
        public static byte[] SerializeResource(MobaGmResource resource, long rawValue)
        {
            if (!ValidResource(resource) || rawValue < 0) throw new ArgumentOutOfRangeException(nameof(rawValue));
            var bytes = new byte[10];
            bytes[0] = 1;
            bytes[1] = (byte)resource;
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(2), rawValue);
            return bytes;
        }

        /// <summary>
        /// 解码资源种类和 Q32.32 原始值，不接受额外数据。
        /// </summary>
        public static bool TryReadResource(byte[] bytes, out MobaGmResource resource, out long rawValue, out string error)
        {
            resource = default;
            rawValue = 0;
            error = "Invalid GM resource payload.";
            if (bytes == null || bytes.Length != 10 || bytes[0] != 1) return false;
            resource = (MobaGmResource)bytes[1];
            rawValue = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(2));
            if (!ValidResource(resource) || rawValue < 0) return false;
            error = null;
            return true;
        }

        private static bool ValidResource(MobaGmResource resource) =>
            resource == MobaGmResource.Hp || resource == MobaGmResource.Mana || resource == MobaGmResource.Rage;

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}

using System;
using System.Collections.Generic;
using MemoryPack;

namespace AbilityKit.Ability.StateSync.Network
{
    /// <summary>
    /// 为快照载荷携带世界标识、帧号及编码标记的传输数据对象。
    /// 本类型不选择增量基线、不重建世界，也不管理帧同步确认游标。
    /// </summary>
    [MemoryPackable]
    public partial class SnapshotMessage
    {
        /// <summary>
        /// 快照归属的世界标识，由调用方填写。
        /// </summary>
        public ulong WorldId { get; set; }

        /// <summary>
        /// 快照对应的状态帧号，不表示帧同步的权威输入确认进度。
        /// </summary>
        public int Frame { get; set; }

        /// <summary>
        /// 消息的时间戳，单位为毫秒；使用 Create 时写入当前 UTC Unix 时间。
        /// </summary>
        public long Timestamp { get; set; }

        /// <summary>
        /// 标记载荷是否为完整快照；仅设置此值不会计算或应用增量。
        /// </summary>
        public bool IsFullSnapshot { get; set; } = true;

        /// <summary>
        /// 标记载荷是否压缩；Pack 和 ParseSnapshot 不根据此值转换字节。
        /// </summary>
        public bool IsCompressed { get; set; }

        /// <summary>
        /// 快照的编码载荷；赋值保存原数组引用，不复制内容。
        /// </summary>
        public byte[] SnapshotData { get; set; } = Array.Empty<byte>();

        /// <summary>
        /// 调用方随消息提供的状态哈希，不由打包器计算或验证。
        /// </summary>
        public uint StateHash { get; set; }

        /// <summary>
        /// 序列化快照并加上创建时间，默认标为全量；世界标识、帧号和哈希由调用方填写。
        /// </summary>
        public static SnapshotMessage Create<T>(T snapshot) where T : class, new()
        {
            var data = MemoryPackSerializer.Serialize(snapshot);
            return new SnapshotMessage
            {
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                SnapshotData = data,
                IsFullSnapshot = true
            };
        }

        /// <summary>
        /// 将载荷直接解码为指定类型；不解压，空载荷或反序列化失败时返回空引用。
        /// </summary>
        public T? ParseSnapshot<T>() where T : class
        {
            if (SnapshotData == null || SnapshotData.Length == 0)
                return null;

            try
            {
                return MemoryPackSerializer.Deserialize<T>(SnapshotData);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 将当前消息包络序列化，不重编码载荷或校验标记与实际字节是否一致。
        /// </summary>
        public byte[] Pack()
        {
            return MemoryPackSerializer.Serialize(this);
        }

        /// <summary>
        /// 反序列化包络；空输入或解码失败时返回空引用，不校验业务字段。
        /// </summary>
        public static SnapshotMessage? Unpack(byte[] data)
        {
            if (data == null || data.Length == 0)
                return null;

            try
            {
                return MemoryPackSerializer.Deserialize<SnapshotMessage>(data);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// 快照请求消息
    /// </summary>
    [MemoryPackable]
    public partial class SnapshotRequestMessage
    {
        /// <summary>
        /// 指定请求快照的世界标识。
        /// </summary>
        public ulong WorldId { get; set; }
        /// <summary>
        /// 请求所覆盖的起始状态帧号；消息类型不校验区间。
        /// </summary>
        public int FromFrame { get; set; }
        /// <summary>
        /// 请求所覆盖的结束状态帧号；范围如何处理由接收方决定。
        /// </summary>
        public int ToFrame { get; set; }
        /// <summary>
        /// 表示请求方要求完整快照；不会在消息对象上自动生成快照。
        /// </summary>
        public bool RequestFullSnapshot { get; set; }
    }

    /// <summary>
    /// 状态哈希验证消息
    /// </summary>
    [MemoryPackable]
    public partial class StateHashMessage
    {
        /// <summary>
        /// 指定状态哈希所属世界。
        /// </summary>
        public ulong WorldId { get; set; }
        /// <summary>
        /// 指定本次状态哈希对应的状态帧号。
        /// </summary>
        public int Frame { get; set; }
        /// <summary>
        /// 携带用于比较的状态哈希，本类型不计算或验证该值。
        /// </summary>
        public uint Hash { get; set; }
        /// <summary>
        /// 携带可选状态字节，默认是空数组；赋值不复制数组。
        /// </summary>
        public byte[] StateData { get; set; } = Array.Empty<byte>();
    }
}

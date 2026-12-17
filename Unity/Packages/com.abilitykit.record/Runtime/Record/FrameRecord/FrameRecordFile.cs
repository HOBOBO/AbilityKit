using System;
using System.Collections.Generic;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 表示帧记录读取后的统一模型；各轨道和索引允许缺失。
    /// </summary>
    [Serializable]
    public sealed class FrameRecordFile
    {
        /// <summary>
        /// 记录会话及世界的元数据，可为空。
        /// </summary>
        public FrameRecordMeta Meta;
        /// <summary>
        /// 已录制的玩家输入条目；列表顺序取决于来源。
        /// </summary>
        public List<FrameRecordInputFrame> Inputs;
        /// <summary>
        /// 已录制的状态哈希采样条目。
        /// </summary>
        public List<FrameRecordStateHashFrame> StateHashes;
        /// <summary>
        /// 已录制的快照条目，同一帧允许有多条。
        /// </summary>
        public List<FrameRecordSnapshotFrame> Snapshots;
        /// <summary>
        /// 可选的帧分块索引，并非所有编解码器都会生成。
        /// </summary>
        public List<FrameRecordChunkIndex> Index;
    }

    /// <summary>
    /// 保存标识、步频、种子和开始时间等录制元数据，不验证其与世界状态一致。
    /// </summary>
    [Serializable]
    public sealed class FrameRecordMeta
    {
        /// <summary>
        /// 标识录制对应的世界实例。
        /// </summary>
        public string WorldId;
        /// <summary>
        /// 描述录制对应的世界类型，由写入方定义。
        /// </summary>
        public string WorldType;
        /// <summary>
        /// 录制时的逻辑步频，单位为每秒帧数。
        /// </summary>
        public int TickRate;
        /// <summary>
        /// 写入方记录的随机种子。
        /// </summary>
        public int RandomSeed;
        /// <summary>
        /// 写入方记录的玩家标识，与各输入条目的发送者字段独立。
        /// </summary>
        public string PlayerId;
        /// <summary>
        /// 录制开始时间，以 Unix 纪元毫秒表示。
        /// </summary>
        public long StartedAtUnixMs;
    }

    /// <summary>
    /// 保存单条玩家输入的帧号、发送者、操作码和负载。
    /// </summary>
    [Serializable]
    public sealed class FrameRecordInputFrame
    {
        /// <summary>
        /// 输入所属的逻辑帧号。
        /// </summary>
        public int Frame;
        /// <summary>
        /// 发送该输入的玩家标识。
        /// </summary>
        public string PlayerId;
        /// <summary>
        /// 输入操作码，由业务解释。
        /// </summary>
        public int OpCode;
        /// <summary>
        /// Base64 编码的输入负载；内置写入器以空字符串表示无负载。
        /// </summary>
        public string PayloadBase64;
    }

    /// <summary>
    /// 保存指定逻辑帧上的状态哈希采样及版本。
    /// </summary>
    [Serializable]
    public sealed class FrameRecordStateHashFrame
    {
        /// <summary>
        /// 哈希采样所属的逻辑帧号。
        /// </summary>
        public int Frame;
        /// <summary>
        /// 哈希方案或数据版本；部分旧格式读取时以同轨道条目序号补值。
        /// </summary>
        public int Version;
        /// <summary>
        /// 状态哈希的无符号原始值。
        /// </summary>
        public uint Hash;
    }

    /// <summary>
    /// 保存单条快照记录的帧号、操作码和负载。
    /// </summary>
    [Serializable]
    public sealed class FrameRecordSnapshotFrame
    {
        /// <summary>
        /// 快照所属的逻辑帧号。
        /// </summary>
        public int Frame;
        /// <summary>
        /// 快照操作码，由业务解释。
        /// </summary>
        public int OpCode;
        /// <summary>
        /// Base64 编码的快照负载；内置写入器以空字符串表示无负载。
        /// </summary>
        public string PayloadBase64;
    }

    /// <summary>
    /// 将闭区间帧范围映射到各轨道列表中左闭右开的条目区间。
    /// </summary>
    [Serializable]
    public sealed class FrameRecordChunkIndex
    {
        /// <summary>
        /// 分块的起始逻辑帧，包含该帧。
        /// </summary>
        public int StartFrame;
        /// <summary>
        /// 分块的终止逻辑帧，包含该帧。
        /// </summary>
        public int EndFrame;

        /// <summary>
        /// 输入区间的起始列表下标，包含该位置。
        /// </summary>
        public int InputStart;
        /// <summary>
        /// 输入区间的结束列表下标，不包含该位置。
        /// </summary>
        public int InputEnd;

        /// <summary>
        /// 哈希采样区间的起始列表下标，包含该位置。
        /// </summary>
        public int StateHashStart;
        /// <summary>
        /// 哈希采样区间的结束列表下标，不包含该位置。
        /// </summary>
        public int StateHashEnd;

        /// <summary>
        /// 快照区间的起始列表下标，包含该位置。
        /// </summary>
        public int SnapshotStart;
        /// <summary>
        /// 快照区间的结束列表下标，不包含该位置。
        /// </summary>
        public int SnapshotEnd;
    }
}

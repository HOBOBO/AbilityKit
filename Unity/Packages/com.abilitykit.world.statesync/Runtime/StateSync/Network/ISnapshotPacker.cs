using System;
using AbilityKit.Ability.StateSync.Snapshot;

namespace AbilityKit.Ability.StateSync.Network
{
    /// <summary>
    /// 快照打包器接口
    /// 用于将 WorldStateSnapshot 序列化为网络传输格式
    /// </summary>
    public interface ISnapshotPacker
    {
        /// <summary>
        /// 打包快照用于网络传输
        /// </summary>
        byte[] Pack(WorldStateSnapshot snapshot);

        /// <summary>
        /// 解包网络数据为快照
        /// </summary>
        WorldStateSnapshot? Unpack(byte[] data);

        /// <summary>
        /// 压缩快照数据
        /// </summary>
        byte[] Compress(byte[] data);

        /// <summary>
        /// 解压缩数据
        /// </summary>
        byte[] Decompress(byte[] data);
    }

    /// <summary>
    /// 以 MemoryPack 读写世界状态快照，可选以 GZip 压缩序列化结果。
    /// </summary>
    public sealed class MemoryPackSnapshotPacker : ISnapshotPacker
    {
        private readonly bool _enableCompression;

        /// <summary>
        /// 配置 Pack 和 Unpack 是否启用自动压缩和解压探测；不影响直接调用 Compress 或 Decompress。
        /// </summary>
        public MemoryPackSnapshotPacker(bool enableCompression = false)
        {
            _enableCompression = enableCompression;
        }

        /// <summary>
        /// 序列化快照；启用压缩且编码结果超过 128 字节时返回 GZip 编码，否则返回原编码。
        /// 此方法不执行基线选择或增量重建；编码或压缩异常向调用方传播。
        /// </summary>
        public byte[] Pack(WorldStateSnapshot snapshot)
        {
            var data = WorldStateSnapshot.Serialize(snapshot);
            
            if (_enableCompression && data.Length > 128)
            {
                return Compress(data);
            }
            
            return data;
        }

        /// <summary>
        /// 将非空载荷解码为快照；启用压缩时先尝试解压，未解压则按原字节解码。
        /// 空输入或解码抛出异常时返回空引用，不将数据导入世界。
        /// </summary>
        public WorldStateSnapshot? Unpack(byte[] data)
        {
            if (data == null || data.Length == 0)
                return null;

            try
            {
                if (_enableCompression && data.Length > 0)
                {
                    /*
                     * 同一配置可能接收未压缩的小载荷；仅在检测到完整的 GZip 魔数且解压成功后替换输入。
                     */
                    var decompressed = TryDecompress(data);
                    if (decompressed != null)
                    {
                        data = decompressed;
                    }
                }

                return WorldStateSnapshot.Deserialize(data);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 直接将非空输入压缩为新的 GZip 字节数组；空引用或长度为零时返回空数组。
        /// </summary>
        public byte[] Compress(byte[] data)
        {
            if (data == null || data.Length == 0)
                return Array.Empty<byte>();

            using var output = new System.IO.MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(data, 0, data.Length);
            }
            return output.ToArray();
        }

        /// <summary>
        /// 尝试解压 GZip 数据；未识别或解压失败时原样返回输入，不复制原数组。
        /// </summary>
        public byte[] Decompress(byte[] data)
        {
            return TryDecompress(data) ?? data;
        }

        private byte[]? TryDecompress(byte[] data)
        {
            if (data == null || data.Length < 2)
                return null;

            /*
             * 两字节魔数只用于选择解压路径，不保证载荷有效；解压失败由调用方按原字节处理。
             */
            if (data[0] == 0x1F && data[1] == 0x8B)
            {
                try
                {
                    using var input = new System.IO.MemoryStream(data);
                    using var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress, leaveOpen: true);
                    using var output = new System.IO.MemoryStream();
                    gzip.CopyTo(output);
                    return output.ToArray();
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }
    }
}

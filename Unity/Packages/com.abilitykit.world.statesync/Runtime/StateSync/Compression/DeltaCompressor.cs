using System;
using System.IO;
using System.IO.Compression;

namespace AbilityKit.Ability.StateSync.Compression
{
    /// <summary>
    /// 对已经编码的字节进行压缩或解压，不计算实体状态差分，也不选择增量快照基线。
    /// 当前仅支持原样透传及 GZip；LZ4 和 Zstd 是保留选项。
    /// </summary>
    public sealed class DeltaCompressor
    {
        /// <summary>
        /// 配置压缩和解压所用的算法；同一份数据应使用对应的算法还原。
        /// </summary>
        public enum CompressionLevel
        {
            /// <summary>
            /// 不压缩，非空输入直接返回原数组。
            /// </summary>
            None = 0,
            /// <summary>
            /// 保留给 LZ4；当前处理非空数据时抛出 NotSupportedException。
            /// </summary>
            Light = 1,
            /// <summary>
            /// 使用 GZip，是构造时的默认选项。
            /// </summary>
            Medium = 2,
            /// <summary>
            /// 保留给 Zstd；当前处理非空数据时抛出 NotSupportedException。
            /// </summary>
            Heavy = 3
        }

        private readonly CompressionLevel _level;

        /// <summary>
        /// 保存指定压缩级别，默认使用 GZip；未定义的枚举值也在处理数据时回退到 GZip。
        /// </summary>
        public DeltaCompressor(CompressionLevel level = CompressionLevel.Medium)
        {
            _level = level;
        }

        /// <summary>
        /// 按配置压缩输入；空引用或长度为零时返回空数组，透传模式不复制非空数组。
        /// 非空输入使用未实现的算法时抛出 NotSupportedException。
        /// </summary>
        public byte[] Compress(byte[] data)
        {
            if (data == null || data.Length == 0) return Array.Empty<byte>();

            switch (_level)
            {
                case CompressionLevel.None:
                    return data;

                case CompressionLevel.Light:
                    return LZ4Compress(data);

                case CompressionLevel.Medium:
                    return GZipCompress(data);

                case CompressionLevel.Heavy:
                    return ZstdCompress(data);

                default:
                    return GZipCompress(data);
            }
        }

        /// <summary>
        /// 按配置解压输入，不自动探测算法；空引用或长度为零时返回空数组。
        /// 透传模式返回原数组；不支持的算法或 GZip 解压错误向调用方抛出。
        /// </summary>
        public byte[] Decompress(byte[] data)
        {
            if (data == null || data.Length == 0) return Array.Empty<byte>();

            switch (_level)
            {
                case CompressionLevel.None:
                    return data;

                case CompressionLevel.Light:
                    return LZ4Decompress(data);

                case CompressionLevel.Medium:
                    return GZipDecompress(data);

                case CompressionLevel.Heavy:
                    return ZstdDecompress(data);

                default:
                    return GZipDecompress(data);
            }
        }

        private static byte[] GZipCompress(byte[] data)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(data, 0, data.Length);
            }
            return output.ToArray();
        }

        private static byte[] GZipDecompress(byte[] data)
        {
            using var input = new MemoryStream(data);
            using var gzip = new GZipStream(input, CompressionMode.Decompress, leaveOpen: true);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }

        private static byte[] LZ4Compress(byte[] data)
        {
            throw new NotSupportedException(
                "LZ4 compression is not yet implemented. " +
                "Install the K4os.Compression.LZ4 NuGet package to enable LZ4 support.");
        }

        private static byte[] LZ4Decompress(byte[] data)
        {
            throw new NotSupportedException(
                "LZ4 decompression is not yet implemented. " +
                "Install the K4os.Compression.LZ4 NuGet package to enable LZ4 support.");
        }

        private static byte[] ZstdCompress(byte[] data)
        {
            throw new NotSupportedException(
                "Zstd compression is not yet implemented. " +
                "Install the ZstdNet NuGet package to enable Zstd support.");
        }

        private static byte[] ZstdDecompress(byte[] data)
        {
            throw new NotSupportedException(
                "Zstd decompression is not yet implemented. " +
                "Install the ZstdNet NuGet package to enable Zstd support.");
        }

        /// <summary>
        /// 按原始字节数的四分之三估算压缩大小，使用整数运算。
        /// 此值与压缩级别及实际内容无关，不能当作容量上界。
        /// </summary>
        public int EstimateCompressedSize(int originalSize)
        {
            return originalSize * 3 / 4;
        }
    }
}

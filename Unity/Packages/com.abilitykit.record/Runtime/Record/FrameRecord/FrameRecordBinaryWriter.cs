using System;
using System.Collections.Generic;
using System.IO;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 将输入、状态哈希和快照按轨道暂存在内存，释放时写入基础二进制文件。
    /// </summary>
    public sealed class FrameRecordBinaryWriter : IFrameRecordWriter
    {
        /*
         * 基础二进制文件标识，按小端存储时对应 ASCII 文本 AKFR。
         */
        private const uint Magic = 0x52464B41;
        private const int Version = 1;

        private readonly string _outputPath;
        private readonly FrameRecordMeta _meta;

        private readonly List<InputFrame> _inputs = new List<InputFrame>(2048);
        private readonly List<FrameRecordStateHashFrame> _stateHashes = new List<FrameRecordStateHashFrame>(256);
        private readonly List<SnapshotFrame> _snapshots = new List<SnapshotFrame>(256);

        private bool _disposed;

        /// <summary>
        /// 待写入的单帧输入条目，负载保存为原始字节。
        /// </summary>
        private sealed class InputFrame
        {
            public int Frame;
            public string PlayerId;
            public int OpCode;
            public byte[] Payload;
        }

        /// <summary>
        /// 待写入的单帧快照条目，负载保存为原始字节。
        /// </summary>
        private sealed class SnapshotFrame
        {
            public int Frame;
            public int OpCode;
            public byte[] Payload;
        }

        /// <summary>
        /// 解析并保存输出路径和元数据引用，空路径使用 battle_record.bin；此时不创建文件。
        /// </summary>
        public FrameRecordBinaryWriter(string outputPath, FrameRecordMeta meta)
        {
            _outputPath = RecordPathResolver.Resolve(string.IsNullOrEmpty(outputPath) ? "battle_record.bin" : outputPath);
            _meta = meta;
        }

        /// <summary>
        /// 追加输入并复制非空负载；已释放时无操作。
        /// </summary>
        public void Append(in PlayerInputCommand cmd)
        {
            if (_disposed) return;

            var payload = cmd.Payload;
            _inputs.Add(new InputFrame
            {
                Frame = cmd.Frame.Value,
                PlayerId = cmd.Player.Value,
                OpCode = cmd.OpCode,
                Payload = payload != null && payload.Length > 0 ? (byte[])payload.Clone() : Array.Empty<byte>(),
            });
        }

        /// <summary>
        /// 追加指定帧的采样版本和哈希原始值；已释放时无操作。
        /// </summary>
        public void AppendStateHash(int frame, int version, uint hash)
        {
            if (_disposed) return;

            _stateHashes.Add(new FrameRecordStateHashFrame
            {
                Frame = frame,
                Version = version,
                Hash = hash,
            });
        }

        /// <summary>
        /// 追加快照并复制非空负载；已释放时无操作。
        /// </summary>
        public void AppendSnapshot(int frame, int opCode, byte[] payload)
        {
            if (_disposed) return;

            _snapshots.Add(new SnapshotFrame
            {
                Frame = frame,
                OpCode = opCode,
                Payload = payload != null && payload.Length > 0 ? (byte[])payload.Clone() : Array.Empty<byte>(),
            });
        }

        /// <summary>
        /// 创建父目录并覆盖目标文件，按各轨道的追加顺序写入；失败向外传播，重复释放不重试。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            var dir = Path.GetDirectoryName(_outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using (var fs = new FileStream(_outputPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Magic);
                bw.Write(Version);

                WriteMeta(bw, _meta);

                bw.Write(_inputs.Count);
                for (int i = 0; i < _inputs.Count; i++)
                {
                    var e = _inputs[i];
                    bw.Write(e.Frame);
                    bw.Write(e.PlayerId ?? string.Empty);
                    bw.Write(e.OpCode);
                    WriteBytes(bw, e.Payload);
                }

                bw.Write(_stateHashes.Count);
                for (int i = 0; i < _stateHashes.Count; i++)
                {
                    var e = _stateHashes[i];
                    if (e == null)
                    {
                        bw.Write(false);
                        continue;
                    }

                    bw.Write(true);
                    bw.Write(e.Frame);
                    bw.Write(e.Version);
                    bw.Write(e.Hash);
                }

                bw.Write(_snapshots.Count);
                for (int i = 0; i < _snapshots.Count; i++)
                {
                    var e = _snapshots[i];
                    bw.Write(e.Frame);
                    bw.Write(e.OpCode);
                    WriteBytes(bw, e.Payload);
                }
            }
        }

        private static void WriteMeta(BinaryWriter bw, FrameRecordMeta meta)
        {
            bw.Write(meta?.WorldId ?? string.Empty);
            bw.Write(meta?.WorldType ?? string.Empty);
            bw.Write(meta != null ? meta.TickRate : 0);
            bw.Write(meta != null ? meta.RandomSeed : 0);
            bw.Write(meta?.PlayerId ?? string.Empty);
            bw.Write(meta != null ? meta.StartedAtUnixMs : 0L);
        }

        private static void WriteBytes(BinaryWriter bw, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                bw.Write(0);
                return;
            }

            bw.Write(bytes.Length);
            bw.Write(bytes);
        }

    }
}

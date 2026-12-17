using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Recording.Core;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 从帧记录模型建立内存查询索引，不应用输入、快照或哈希到世界。
    /// </summary>
    public sealed class FrameRecordReplaySource : IFrameReplaySource
    {
        private readonly Dictionary<int, List<PlayerInputCommand>> _inputsByFrame;
        private readonly Dictionary<int, List<WorldStateSnapshot>> _snapshotsByFrame;
        private readonly Dictionary<int, (WorldStateHash hash, int version)> _hashByFrame;

        /// <summary>
        /// 按文件列表顺序分组并立即解码负载，不依赖文件分块索引；空文件视为空记录，无效 Base64 向外抛错。
        /// </summary>
        public FrameRecordReplaySource(FrameRecordFile file)
        {
            _inputsByFrame = new Dictionary<int, List<PlayerInputCommand>>(file?.Inputs?.Count ?? 0);
            _snapshotsByFrame = new Dictionary<int, List<WorldStateSnapshot>>(file?.Snapshots?.Count ?? 0);
            _hashByFrame = new Dictionary<int, (WorldStateHash hash, int version)>(file?.StateHashes?.Count ?? 0);

            if (file?.Inputs != null)
            {
                for (int i = 0; i < file.Inputs.Count; i++)
                {
                    var e = file.Inputs[i];
                    if (e == null) continue;

                    var payload = string.IsNullOrEmpty(e.PayloadBase64) ? Array.Empty<byte>() : Convert.FromBase64String(e.PayloadBase64);
                    var cmd = new PlayerInputCommand(new FrameIndex(e.Frame), new PlayerId(e.PlayerId), e.OpCode, payload);

                    if (!_inputsByFrame.TryGetValue(e.Frame, out var list))
                    {
                        list = new List<PlayerInputCommand>(2);
                        _inputsByFrame[e.Frame] = list;
                    }
                    list.Add(cmd);
                }
            }

            if (file?.Snapshots != null)
            {
                for (int i = 0; i < file.Snapshots.Count; i++)
                {
                    var e = file.Snapshots[i];
                    if (e == null) continue;

                    var payload = string.IsNullOrEmpty(e.PayloadBase64) ? Array.Empty<byte>() : Convert.FromBase64String(e.PayloadBase64);
                    if (!_snapshotsByFrame.TryGetValue(e.Frame, out var list) || list == null)
                    {
                        list = new List<WorldStateSnapshot>(2);
                        _snapshotsByFrame[e.Frame] = list;
                    }
                    list.Add(new WorldStateSnapshot(e.OpCode, payload));
                }
            }

            if (file?.StateHashes != null)
            {
                for (int i = 0; i < file.StateHashes.Count; i++)
                {
                    var e = file.StateHashes[i];
                    if (e == null) continue;
                    _hashByFrame[e.Frame] = (new WorldStateHash(e.Hash), e.Version);
                }
            }
        }

        /// <summary>
        /// 返回同帧输入的原有顺序和只读列表接口，不另建副本；无记录时返回假和空列表。
        /// </summary>
        public bool TryGetInputs(FrameIndex frame, out IReadOnlyList<PlayerInputCommand> inputs)
        {
            if (_inputsByFrame.TryGetValue(frame.Value, out var list) && list != null)
            {
                inputs = list;
                return true;
            }

            inputs = Array.Empty<PlayerInputCommand>();
            return false;
        }

        /// <summary>
        /// 返回同帧快照的原有顺序和只读列表接口，不另建副本；无记录时返回假和空列表。
        /// </summary>
        public bool TryGetSnapshots(FrameIndex frame, out IReadOnlyList<WorldStateSnapshot> snapshots)
        {
            if (_snapshotsByFrame.TryGetValue(frame.Value, out var list) && list != null)
            {
                snapshots = list;
                return true;
            }

            snapshots = Array.Empty<WorldStateSnapshot>();
            return false;
        }

        /// <summary>
        /// 取该帧的第一条快照；无记录时返回假及默认值。
        /// </summary>
        public bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot)
        {
            if (_snapshotsByFrame.TryGetValue(frame.Value, out var list) && list != null && list.Count > 0)
            {
                snapshot = list[0];
                return true;
            }

            snapshot = default;
            return false;
        }

        /// <summary>
        /// 取该帧最后出现的哈希采样及其版本；无记录时返回假并重置输出。
        /// </summary>
        public bool TryGetStateHash(FrameIndex frame, out WorldStateHash hash, out int version)
        {
            if (_hashByFrame.TryGetValue(frame.Value, out var it))
            {
                hash = it.hash;
                version = it.version;
                return true;
            }

            hash = default;
            version = 0;
            return false;
        }
    }
}

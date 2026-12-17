using System;
using AbilityKit.Core.Buffers;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 按帧号模容量保存回滚检查点；同槽覆盖旧数据，缓冲区持有独立载荷副本。
    /// </summary>
    public sealed class RollbackSnapshotRingBuffer
    {
        private readonly object _sync = new object();
        private readonly int _capacity;
        private readonly FrameIndex[] _frames;
        private readonly int[] _versions;
        private readonly PooledBufferOwner<WorldRollbackSnapshotEntry>[] _entryOwners;
        private readonly bool[] _has;

        /// <summary>
        /// 创建固定槽数的快照缓冲区；容量必须大于零。
        /// </summary>
        public RollbackSnapshotRingBuffer(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _frames = new FrameIndex[_capacity];
            _versions = new int[_capacity];
            _entryOwners = new PooledBufferOwner<WorldRollbackSnapshotEntry>[_capacity];
            _has = new bool[_capacity];
        }

        /// <summary>
        /// 获取可保留的快照槽数，而非已记录数量。
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// 写入快照并复制条目及载荷；调用方可在返回后修改原数据。
        /// </summary>
        public void Store(in WorldRollbackSnapshot snapshot)
        {
            Store(snapshot.Frame, snapshot.Entries, snapshot.Version);
        }

        /// <summary>
        /// 深拷贝条目及载荷后写入帧槽；允许从借用的连续条目直接存储，避免中间数组。
        /// </summary>
        public void Store(FrameIndex frame, ReadOnlySpan<WorldRollbackSnapshotEntry> entries, int version)
        {
            var ownedEntries = CloneEntriesToOwner(entries);
            var idx = Mod(frame.Value, _capacity);
            PooledBufferOwner<WorldRollbackSnapshotEntry> previousOwner = null;

            try
            {
                lock (_sync)
                {
                    previousOwner = _entryOwners[idx];
                    _frames[idx] = frame;
                    _versions[idx] = version;
                    _entryOwners[idx] = ownedEntries;
                    _has[idx] = true;
                    ownedEntries = null;
                }
            }
            finally
            {
                ownedEntries?.Dispose();
            }

            previousOwner?.Dispose();
        }

        /// <summary>
        /// 读取仍保留的目标帧，返回独立的条目及载荷副本；未命中时输出默认值。
        /// </summary>
        public bool TryGet(FrameIndex frame, out WorldRollbackSnapshot snapshot)
        {
            lock (_sync)
            {
                var idx = Mod(frame.Value, _capacity);
                if (_has[idx] && _frames[idx].Value == frame.Value)
                {
                    snapshot = new WorldRollbackSnapshot(
                        _versions[idx],
                        _frames[idx],
                        CloneEntriesToArray(_entryOwners[idx].Span));
                    return true;
                }
            }

            snapshot = default;
            return false;
        }

        /// <summary>
        /// 使全部记录失效并归还池化条目存储；此前返回的副本不受影响。
        /// </summary>
        public void Clear()
        {
            lock (_sync)
            {
                for (int i = 0; i < _has.Length; i++)
                {
                    if (_has[i])
                    {
                        _entryOwners[i]?.Dispose();
                        _entryOwners[i] = null;
                        _frames[i] = default;
                        _versions[i] = default;
                    }
                }

                Array.Clear(_has, 0, _has.Length);
            }
        }

        private static PooledBufferOwner<WorldRollbackSnapshotEntry> CloneEntriesToOwner(
            ReadOnlySpan<WorldRollbackSnapshotEntry> entries)
        {
            var owner = PooledBufferOwner<WorldRollbackSnapshotEntry>.Rent(
                entries.Length,
                PooledBufferClearMode.OnReturn);

            try
            {
                var clone = owner.Span;
                for (int i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    var payload = entry.Payload == null || entry.Payload.Length == 0
                        ? Array.Empty<byte>()
                        : (byte[])entry.Payload.Clone();
                    clone[i] = new WorldRollbackSnapshotEntry(entry.Key, payload);
                }

                return owner;
            }
            catch
            {
                owner.Dispose();
                throw;
            }
        }

        internal bool Contains(FrameIndex frame)
        {
            lock (_sync)
            {
                var index = Mod(frame.Value, _capacity);
                return _has[index] && _frames[index].Value == frame.Value;
            }
        }

        internal void DiscardAfter(FrameIndex frame)
        {
            lock (_sync)
            {
                for (var index = 0; index < _capacity; index++)
                {
                    if (!_has[index] || _frames[index].Value <= frame.Value) continue;
                    _entryOwners[index]?.Dispose();
                    _entryOwners[index] = null;
                    _frames[index] = default;
                    _versions[index] = default;
                    _has[index] = false;
                }
            }
        }

        private static WorldRollbackSnapshotEntry[] CloneEntriesToArray(
            ReadOnlySpan<WorldRollbackSnapshotEntry> entries)
        {
            if (entries.IsEmpty)
            {
                return Array.Empty<WorldRollbackSnapshotEntry>();
            }

            var clone = new WorldRollbackSnapshotEntry[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                var payload = entry.Payload == null || entry.Payload.Length == 0
                    ? Array.Empty<byte>()
                    : (byte[])entry.Payload.Clone();
                clone[i] = new WorldRollbackSnapshotEntry(entry.Key, payload);
            }

            return clone;
        }

        private static int Mod(int x, int m)
        {
            var r = x % m;
            return r < 0 ? r + m : r;
        }
    }
}

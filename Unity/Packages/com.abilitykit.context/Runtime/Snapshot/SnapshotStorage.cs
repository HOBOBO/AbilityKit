using System;
using System.Collections.Generic;
using System.Linq;

namespace AbilityKit.Context
{
    /// <summary>
    /// 快照存储管理器
    /// 保存实体最新视图及有界受管快照历史，不负责落盘或自动采集。
    /// </summary>
    public sealed partial class SnapshotStorage : IContextSnapshotReader
    {
        /// <summary>
        /// 保存最新视图的载荷、索引字段和存储时间，并记录是否关联受管历史。
        /// </summary>
        private sealed class SnapshotRecord
        {
            public IContextSnapshot Snapshot;
            public long Version;
            public int Frame;
            public long SavedAtMs;
            public long SourceEntityId;
            public long OwnerEntityId;
            public long SnapshotId;
        }

        private readonly Dictionary<long, SnapshotRecord> _snapshots = new Dictionary<long, SnapshotRecord>();
        private readonly Dictionary<long, HashSet<long>> _bySource = new Dictionary<long, HashSet<long>>();
        private readonly Dictionary<long, HashSet<long>> _byOwner = new Dictionary<long, HashSet<long>>();
        private readonly Dictionary<long, int> _latestFrameByEntity = new Dictionary<long, int>();
        private readonly Dictionary<long, long> _latestVersionByEntity = new Dictionary<long, long>();
        private readonly object _lock = new object();

        /// <summary>
        /// 保存或替换实体的旧式最新视图，保留载荷引用；不可变载荷或已存在受管历史的实体须使用受管入口。
        /// </summary>
        public void Save(IContextSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot is IImmutableContextSnapshot)
                throw new InvalidOperationException("Immutable snapshots must use SaveManaged with explicit capture metadata.");

            lock (_lock)
            {
                if (_historyByEntity.ContainsKey(snapshot.EntityId))
                    throw new InvalidOperationException("Cannot replace managed history with a legacy snapshot. Remove the entity snapshots first.");
                RemoveIndexes(snapshot.EntityId);

                var record = new SnapshotRecord
                {
                    Snapshot = snapshot,
                    Version = snapshot is IVersionedContextSnapshot versioned ? versioned.Version : GetNextVersion(snapshot.EntityId),
                    Frame = snapshot is IVersionedContextSnapshot versionedSnapshot ? versionedSnapshot.Frame : 0,
                    SavedAtMs = TimeUtil.CurrentTimeMs,
                    SourceEntityId = snapshot is ISourceContext sourceContext ? sourceContext.SourceEntityId : 0,
                    OwnerEntityId = snapshot is IOwnerContext ownerContext ? ownerContext.OwnerEntityId : 0
                };

                _snapshots[snapshot.EntityId] = record;
                _latestFrameByEntity[snapshot.EntityId] = record.Frame;
                _latestVersionByEntity[snapshot.EntityId] = record.Version;

                if (record.SourceEntityId > 0)
                    AddIndex(_bySource, record.SourceEntityId, snapshot.EntityId);

                if (record.OwnerEntityId > 0)
                    AddIndex(_byOwner, record.OwnerEntityId, snapshot.EntityId);
            }
        }

        /// <summary>
        /// 按实体编号获取最新视图的载荷引用；缺失时返回空引用，不校验代次。
        /// </summary>
        public IContextSnapshot Get(long entityId)
        {
            lock (_lock)
            {
                return _snapshots.TryGetValue(entityId, out var record) ? record.Snapshot : null;
            }
        }

        /// <summary>
        /// 按实体编号读取最新视图及其元数据，缺失时输出默认记录。
        /// </summary>
        public bool TryGetRecord(long entityId, out ContextSnapshotRecord record)
        {
            lock (_lock)
            {
                if (_snapshots.TryGetValue(entityId, out var snapshotRecord))
                {
                    record = snapshotRecord.SnapshotId != 0
                        ? _history[snapshotRecord.SnapshotId]
                        : new ContextSnapshotRecord(snapshotRecord.Snapshot, snapshotRecord.Version, snapshotRecord.Frame, snapshotRecord.SavedAtMs);
                    return true;
                }
            }

            record = default;
            return false;
        }

        /// <summary>
        /// 返回按来源实体索引的最新载荷列表副本，不复制载荷，不保证顺序。
        /// </summary>
        public IEnumerable<IContextSnapshot> GetBySource(long sourceEntityId)
        {
            lock (_lock)
            {
                if (!_bySource.TryGetValue(sourceEntityId, out var ids))
                    return Enumerable.Empty<IContextSnapshot>();

                return ids.Where(id => _snapshots.ContainsKey(id)).Select(id => _snapshots[id].Snapshot).ToList();
            }
        }

        /// <summary>
        /// 返回按所有者实体索引的最新载荷列表副本，不复制载荷，不保证顺序。
        /// </summary>
        public IEnumerable<IContextSnapshot> GetByOwner(long ownerEntityId)
        {
            lock (_lock)
            {
                if (!_byOwner.TryGetValue(ownerEntityId, out var ids))
                    return Enumerable.Empty<IContextSnapshot>();

                return ids.Where(id => _snapshots.ContainsKey(id)).Select(id => _snapshots[id].Snapshot).ToList();
            }
        }

        /// <summary>
        /// 通知支持可变销毁标记的最新载荷；不删除记录，也不修改受管采集标志。
        /// </summary>
        public void MarkDestroyed(long entityId)
        {
            lock (_lock)
            {
                if (_snapshots.TryGetValue(entityId, out var record) && record.Snapshot is IDestroyableSnapshot destroyable)
                    destroyable.MarkDestroyed();
            }
        }

        /// <summary>
        /// 移除指定实体的最新视图、受管历史及相关索引；即使记录被保留也会删除。
        /// </summary>
        public bool Remove(long entityId)
        {
            lock (_lock)
            {
                var existed = _snapshots.ContainsKey(entityId);
                RemoveHistoryForEntity(entityId);
                if (!_snapshots.TryGetValue(entityId, out var record))
                    return existed;

                RemoveIndexes(entityId);
                _snapshots.Remove(entityId);
                _latestFrameByEntity.Remove(entityId);
                _latestVersionByEntity.Remove(entityId);
                return true;
            }
        }

        /// <summary>
        /// 捕获同步本地恢复中的快照索引，以便补偿裁剪操作；不会复制或还原载荷。恢复期间不得修改载荷或另行保存快照。
        /// </summary>
        public Action CaptureLocalPruningCompensation()
        {
            lock (_lock)
            {
                var latest = new Dictionary<long, SnapshotRecord>(_snapshots);
                var frames = new Dictionary<long, int>(_latestFrameByEntity);
                var versions = new Dictionary<long, long>(_latestVersionByEntity);
                var history = new Dictionary<long, ContextSnapshotRecord>(_history);
                var retained = new Dictionary<long, int>(_retained);
                var order = _saveOrder.ToArray();
                var source = _bySource.ToDictionary(p => p.Key, p => new HashSet<long>(p.Value));
                var owner = _byOwner.ToDictionary(p => p.Key, p => new HashSet<long>(p.Value));
                var entities = _historyByEntity.ToDictionary(p => p.Key, p => new List<long>(p.Value));
                return () =>
                {
                    lock (_lock)
                    {
                        _snapshots.Clear(); foreach (var p in latest) _snapshots.Add(p.Key, p.Value);
                        _latestFrameByEntity.Clear(); foreach (var p in frames) _latestFrameByEntity.Add(p.Key, p.Value);
                        _latestVersionByEntity.Clear(); foreach (var p in versions) _latestVersionByEntity.Add(p.Key, p.Value);
                        _history.Clear(); foreach (var p in history) _history.Add(p.Key, p.Value);
                        _retained.Clear(); foreach (var p in retained) _retained.Add(p.Key, p.Value);
                        _bySource.Clear(); foreach (var p in source) _bySource.Add(p.Key, new HashSet<long>(p.Value));
                        _byOwner.Clear(); foreach (var p in owner) _byOwner.Add(p.Key, new HashSet<long>(p.Value));
                        _historyByEntity.Clear(); foreach (var p in entities) _historyByEntity.Add(p.Key, new List<long>(p.Value));
                        _saveOrder.Clear(); _orderNodes.Clear();
                        foreach (var id in order) _orderNodes.Add(id, _saveOrder.AddLast(id));
                    }
                };
            }
        }

        /// <summary>
        /// 移除当前最新视图中编号不小于边界的实体记录，包括它们的历史。
        /// </summary>
        public void RemoveFromEntityId(long firstEntityId)
        {
            lock (_lock)
            {
                var ids = _snapshots.Keys.Where(id => id >= firstEntityId).ToArray();
                foreach (var id in ids) Remove(id);
            }
        }

        /// <summary>
        /// 清空快照记录、索引和保留计数，但保留类型登记且不重用快照编号。
        /// </summary>
        public void Clear()
        {
            lock (_lock)
            {
                _snapshots.Clear();
                _bySource.Clear();
                _byOwner.Clear();
                _latestFrameByEntity.Clear();
                _latestVersionByEntity.Clear();
                ClearHistory();
            }
        }

        /// <summary>
        /// 返回拥有最新视图的实体数，不是受管历史总数。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_lock)
                    return _snapshots.Count;
            }
        }

        /// <summary>
        /// 返回最新视图的业务版本；无记录时返回零。
        /// </summary>
        public long GetLatestVersion(long entityId)
        {
            lock (_lock)
                return _latestVersionByEntity.TryGetValue(entityId, out var version) ? version : 0;
        }

        /// <summary>
        /// 返回最新视图的采集帧；无记录时返回零。
        /// </summary>
        public int GetLatestFrame(long entityId)
        {
            lock (_lock)
                return _latestFrameByEntity.TryGetValue(entityId, out var frame) ? frame : 0;
        }

        private long GetNextVersion(long entityId)
        {
            return _latestVersionByEntity.TryGetValue(entityId, out var current) ? current + 1 : 1;
        }

        private static void AddIndex(Dictionary<long, HashSet<long>> index, long key, long entityId)
        {
            if (!index.TryGetValue(key, out var ids))
            {
                ids = new HashSet<long>();
                index[key] = ids;
            }

            ids.Add(entityId);
        }

        private void RemoveIndexes(long entityId)
        {
            if (_snapshots.TryGetValue(entityId, out var existing))
            {
                if (existing.SourceEntityId > 0 && _bySource.TryGetValue(existing.SourceEntityId, out var sourceIds))
                {
                    sourceIds.Remove(entityId);
                    if (sourceIds.Count == 0)
                        _bySource.Remove(existing.SourceEntityId);
                }

                if (existing.OwnerEntityId > 0 && _byOwner.TryGetValue(existing.OwnerEntityId, out var ownerIds))
                {
                    ownerIds.Remove(entityId);
                    if (ownerIds.Count == 0)
                        _byOwner.Remove(existing.OwnerEntityId);
                }
            }
        }
    }

    /// <summary>
    /// 为快照提供来源实体编号，供最新视图建立来源索引。
    /// </summary>
    public interface ISourceContext
    {
        /// <summary>
        /// 返回来源实体编号；存储只索引正数编号。
        /// </summary>
        long SourceEntityId { get; }
    }

    /// <summary>
    /// 为快照提供所有者编号，供最新视图建立所有者索引。
    /// </summary>
    public interface IOwnerContext
    {
        /// <summary>
        /// 返回所有者实体编号；存储只索引正数编号。
        /// </summary>
        long OwnerEntityId { get; }
    }

    /// <summary>
    /// 旧式快照的可变销毁标记，不可用于受管不可变载荷。
    /// </summary>
    public interface IDestroyableSnapshot
    {
        /// <summary>
        /// 返回旧式载荷当前的销毁标志。
        /// </summary>
        bool IsDestroyed { get; }
        /// <summary>
        /// 更新旧式载荷的销毁标志，不负责从存储删除记录。
        /// </summary>
        void MarkDestroyed();
    }
}

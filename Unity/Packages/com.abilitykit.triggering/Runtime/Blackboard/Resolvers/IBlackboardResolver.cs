using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 把板标识解析到当前运行时黑板，接口不要求创建缺失实例。
    /// </summary>
    public interface IBlackboardResolver
    {
        /// <summary>
        /// 查询指定板标识对应的运行时实例，未找到时返回 false。
        /// </summary>
        bool TryResolve(int boardId, out IBlackboard blackboard);
    }

    /// <summary>
    /// 在板解析外允许宿主安装和撤销板映射。
    /// </summary>
    public interface IMutableBlackboardResolver : IBlackboardResolver
    {
        /// <summary>
        /// 添加或替换解析映射；不迁移被替换的实例数据。
        /// </summary>
        void Register(int boardId, IBlackboard blackboard);
        /// <summary>
        /// 移除指定映射；以返回值报告是否存在该映射。
        /// </summary>
        bool Unregister(int boardId);
    }

    /// <summary>
    /// 管理所有者局部板实例的装配与留存，不接管宿主对象生命周期。
    /// </summary>
    public interface IOwnerBlackboardStore
    {
        /// <summary>
        /// 返回已有解析器或按当前模板创建；不增加留存次数，所有者键不得为零。
        /// </summary>
        IBlackboardResolver GetOrCreate(long ownerKey);
        /// <summary>
        /// 取得所有者解析器并增加留存次数；调用方需配对释放。
        /// </summary>
        IBlackboardResolver Acquire(long ownerKey);
        /// <summary>
        /// 查询已装配所有者，不应用模板或增加留存次数。
        /// </summary>
        bool TryGet(long ownerKey, out IBlackboardResolver resolver);
        /// <summary>
        /// 释放一次所有者占用；存储可在最后一次释放时移除其局部板。
        /// </summary>
        bool Release(long ownerKey);
        /// <summary>
        /// 设置后续装配使用的所有者模板；选择释放现有项时同时清除已登记所有者与留存计数。
        /// </summary>
        void Configure(IEnumerable<BlackboardInitializationPlan> plans, bool releaseExisting = true);
    }

    /// <summary>
    /// 增加所有者值快照能力；常规恢复不变动所有者集合。
    /// </summary>
    public interface IOwnerBlackboardSnapshotStore : IOwnerBlackboardStore
    {
        /// <summary>
        /// 捕获已存在目标的值快照；不创建缺失目标。
        /// </summary>
        bool TryCaptureSnapshot(long ownerKey, out BlackboardSnapshot snapshot, out string error);
        /// <summary>
        /// 尝试以快照恢复现有目标的值；不会将快照当作新板配置。
        /// </summary>
        bool TryRestoreSnapshot(long ownerKey, BlackboardSnapshot snapshot, out string error);
        /// <summary>
        /// 捕获存储中所有已登记所有者的值快照，不捕获解析器或订阅。
        /// </summary>
        bool TryCaptureSnapshotSet(out BlackboardSnapshotSet snapshotSet, out string error);
        /// <summary>
        /// 校验现有成员关系和各板声明后恢复值；不创建或移除所有者。
        /// </summary>
        bool TryRestoreSnapshotSet(BlackboardSnapshotSet snapshotSet, out string error);
    }

    /// <summary>
    /// 提供所有者快照集合的独立预检入口。
    /// </summary>
    public interface IOwnerBlackboardSnapshotValidator
    {
        /// <summary>
        /// 只读检查快照版本、所有者成员及各板声明，不导入值。
        /// </summary>
        bool TryValidateSnapshotSet(BlackboardSnapshotSet snapshotSet, out string error);
    }

    /// <summary>
    /// 以首选板覆盖后备板，同一板不合并两侧键；快照操作面向首选板。
    /// </summary>
    public sealed class CompositeBlackboardResolver : IBlackboardResolver, IBlackboardSnapshotResolver
    {
        private readonly IBlackboardResolver _primary;
        private readonly IBlackboardResolver _fallback;

        /// <summary>
        /// 组合首选与后备解析器，不转移解析器或黑板所有权。
        /// </summary>
        public CompositeBlackboardResolver(IBlackboardResolver primary, IBlackboardResolver fallback)
        {
            _primary = primary ?? throw new ArgumentNullException(nameof(primary));
            _fallback = fallback;
        }

        /// <summary>
        /// 先查首选解析器，未命中再回退到后备解析器。
        /// </summary>
        public bool TryResolve(int boardId, out IBlackboard blackboard)
        {
            if (_primary.TryResolve(boardId, out blackboard)) return true;
            if (_fallback != null && _fallback.TryResolve(boardId, out blackboard)) return true;
            blackboard = null;
            return false;
        }

        /// <summary>
        /// 捕获已存在目标的值快照；不创建缺失目标。
        /// </summary>
        public bool TryCaptureSnapshot(int boardId, out BlackboardSnapshotBoard snapshot, out string error)
        {
            if (_primary.TryResolve(boardId, out var blackboard) && blackboard is IBlackboardSnapshotParticipant participant)
                return participant.TryCaptureSnapshot(boardId, out snapshot, out error);
            snapshot = null;
            error = $"Primary Blackboard board {boardId} does not support snapshots.";
            return false;
        }

        /// <summary>
        /// 在不写入当前值的情况下检查板快照能否导入。
        /// </summary>
        public bool ValidateSnapshot(BlackboardSnapshotBoard snapshot, out string error)
        {
            if (snapshot != null && _primary.TryResolve(snapshot.BoardId, out var blackboard) && blackboard is IBlackboardSnapshotParticipant participant)
                return participant.ValidateSnapshot(snapshot, out error);
            error = $"Primary Blackboard board does not support snapshots. boardId={snapshot?.BoardId}.";
            return false;
        }

        /// <summary>
        /// 尝试以快照恢复现有目标的值；不会将快照当作新板配置。
        /// </summary>
        public bool TryRestoreSnapshot(BlackboardSnapshotBoard snapshot, out string error)
        {
            if (snapshot != null && _primary.TryResolve(snapshot.BoardId, out var blackboard) && blackboard is IBlackboardSnapshotParticipant participant)
                return participant.TryRestoreSnapshot(snapshot, out error);
            error = $"Primary Blackboard board does not support snapshots. boardId={snapshot?.BoardId}.";
            return false;
        }
    }

    /// <summary>
    /// 按板标识定位可捕获、校验和恢复快照的黑板。
    /// </summary>
    public interface IBlackboardSnapshotResolver
    {
        /// <summary>
        /// 捕获已存在目标的值快照；不创建缺失目标。
        /// </summary>
        bool TryCaptureSnapshot(int boardId, out BlackboardSnapshotBoard snapshot, out string error);
        /// <summary>
        /// 在不写入当前值的情况下检查板快照能否导入。
        /// </summary>
        bool ValidateSnapshot(BlackboardSnapshotBoard snapshot, out string error);
        /// <summary>
        /// 尝试以快照恢复现有目标的值；不会将快照当作新板配置。
        /// </summary>
        bool TryRestoreSnapshot(BlackboardSnapshotBoard snapshot, out string error);
    }

    /// <summary>
    /// 按所有者键分配局部黑板并可回退到共享板；快照不写入后备板。
    /// </summary>
    public sealed partial class OwnerBlackboardStore : IOwnerBlackboardSnapshotStore, IOwnerBlackboardSnapshotValidator, IOwnerBlackboardMembershipSnapshotStore
    {
        private readonly IBlackboardResolver _fallback;
        private readonly Dictionary<long, IBlackboardResolver> _owners =
            new Dictionary<long, IBlackboardResolver>();
        private readonly Dictionary<long, int> _retainCounts = new Dictionary<long, int>();
        private List<BlackboardInitializationPlan> _plans =
            new List<BlackboardInitializationPlan>();

        /// <summary>
        /// 创建空所有者存储，可指定后备板解析器但不管理其生命周期。
        /// </summary>
        public OwnerBlackboardStore(IBlackboardResolver fallback = null)
        {
            _fallback = fallback;
        }

        /// <summary>
        /// 返回已有解析器或按当前模板创建；不增加留存次数，所有者键不得为零。
        /// </summary>
        public IBlackboardResolver GetOrCreate(long ownerKey)
        {
            if (ownerKey == 0) throw new ArgumentOutOfRangeException(nameof(ownerKey));
            if (_owners.TryGetValue(ownerKey, out var resolver)) return resolver;

            var local = new DictionaryBlackboardResolver(_plans.Count);
            BlackboardInitialization.Apply(
                _plans,
                local,
                BlackboardInitializationScopes.Owner,
                replaceExisting: true);
            resolver = new CompositeBlackboardResolver(local, _fallback);
            _owners.Add(ownerKey, resolver);
            return resolver;
        }

        /// <summary>
        /// 取得所有者解析器并增加留存次数；调用方需配对释放。
        /// </summary>
        public IBlackboardResolver Acquire(long ownerKey)
        {
            var resolver = GetOrCreate(ownerKey);
            _retainCounts.TryGetValue(ownerKey, out var retainCount);
            _retainCounts[ownerKey] = checked(retainCount + 1);
            return resolver;
        }

        /// <summary>
        /// 查询已装配所有者，不应用模板或增加留存次数。
        /// </summary>
        public bool TryGet(long ownerKey, out IBlackboardResolver resolver)
        {
            if (ownerKey == 0)
            {
                resolver = null;
                return false;
            }

            return _owners.TryGetValue(ownerKey, out resolver);
        }

        /// <summary>
        /// 减少留存次数；最后一次释放或未留存时撤销所有者映射。
        /// </summary>
        public bool Release(long ownerKey)
        {
            if (ownerKey == 0 || !_owners.ContainsKey(ownerKey)) return false;
            if (_retainCounts.TryGetValue(ownerKey, out var retainCount))
            {
                if (retainCount > 1)
                {
                    _retainCounts[ownerKey] = retainCount - 1;
                    return true;
                }

                _retainCounts.Remove(ownerKey);
            }
            return _owners.Remove(ownerKey);
        }

        /// <summary>
        /// 设置后续装配使用的所有者模板；选择释放现有项时同时清除已登记所有者与留存计数。
        /// </summary>
        public void Configure(IEnumerable<BlackboardInitializationPlan> plans, bool releaseExisting = true)
        {
            var next = new List<BlackboardInitializationPlan>();
            if (plans != null)
            {
                foreach (var plan in plans)
                {
                    if (plan != null && BlackboardInitializationScopes.IsOwner(plan.Scope))
                        next.Add(plan);
                }
            }

            _plans = next;
            if (releaseExisting)
            {
                _owners.Clear();
                _retainCounts.Clear();
            }
        }

        /// <summary>
        /// 捕获已存在目标的值快照；不创建缺失目标。
        /// </summary>
        public bool TryCaptureSnapshot(long ownerKey, out BlackboardSnapshot snapshot, out string error)
        {
            snapshot = null;
            error = null;
            if (ownerKey == 0 || !_owners.TryGetValue(ownerKey, out var resolver))
            {
                error = $"Owner Blackboard resolver was not found. ownerKey={ownerKey}.";
                return false;
            }
            var result = new BlackboardSnapshot { OwnerKey = ownerKey };
            for (var i = 0; i < _plans.Count; i++)
            {
                var plan = _plans[i];
                if (!resolver.TryResolve(plan.BoardId, out _) ||
                    !(resolver is IBlackboardSnapshotResolver snapshotResolver) ||
                    !snapshotResolver.TryCaptureSnapshot(plan.BoardId, out var board, out error))
                {
                    error = error ?? $"Owner Blackboard board could not be snapshotted. boardId={plan.BoardId}.";
                    return false;
                }
                result.Boards.Add(board);
            }
            result.Boards.Sort((left, right) => left.BoardId.CompareTo(right.BoardId));
            error = null;
            snapshot = result;
            return true;
        }

        /// <summary>
        /// 尝试以快照恢复现有目标的值；不会将快照当作新板配置。
        /// </summary>
        public bool TryRestoreSnapshot(long ownerKey, BlackboardSnapshot snapshot, out string error)
        {
            error = null;
            if (snapshot == null)
            {
                error = "Blackboard snapshot is required.";
                return false;
            }
            if (snapshot.Version != BlackboardSnapshot.CurrentVersion)
            {
                error = $"Unsupported Blackboard snapshot version {snapshot.Version}. expected={BlackboardSnapshot.CurrentVersion}.";
                return false;
            }
            if (snapshot.OwnerKey != ownerKey)
            {
                error = $"Blackboard snapshot owner mismatch. expected={ownerKey} actual={snapshot.OwnerKey}.";
                return false;
            }
            if (!_owners.TryGetValue(ownerKey, out var resolver) || !(resolver is IBlackboardSnapshotResolver snapshotResolver))
            {
                error = $"Owner Blackboard resolver was not found or does not support snapshots. ownerKey={ownerKey}.";
                return false;
            }
            var boards = snapshot.Boards ?? new List<BlackboardSnapshotBoard>();
            if (boards.Count != _plans.Count)
            {
                error = $"Blackboard snapshot board count mismatch. expected={_plans.Count} actual={boards.Count}.";
                return false;
            }
            var byId = new Dictionary<int, BlackboardSnapshotBoard>();
            for (var i = 0; i < boards.Count; i++)
            {
                var board = boards[i];
                if (board == null || !byId.TryAdd(board.BoardId, board))
                {
                    error = "Blackboard snapshot contains duplicate or missing board entries.";
                    return false;
                }
            }
            for (var i = 0; i < _plans.Count; i++)
            {
                var plan = _plans[i];
                if (!byId.TryGetValue(plan.BoardId, out var board) || !snapshotResolver.ValidateSnapshot(board, out error))
                {
                    error = error ?? $"Blackboard snapshot is missing boardId={plan.BoardId}.";
                    return false;
                }
            }
            for (var i = 0; i < _plans.Count; i++)
            {
                if (!snapshotResolver.TryRestoreSnapshot(byId[_plans[i].BoardId], out error)) return false;
            }
            error = null;
            return true;
        }

        /// <summary>
        /// 捕获存储中所有已登记所有者的值快照，不捕获解析器或订阅。
        /// </summary>
        public bool TryCaptureSnapshotSet(out BlackboardSnapshotSet snapshotSet, out string error)
        {
            snapshotSet = new BlackboardSnapshotSet();
            var ownerKeys = new List<long>(_owners.Keys);
            ownerKeys.Sort();
            for (var i = 0; i < ownerKeys.Count; i++)
            {
                if (!TryCaptureSnapshot(ownerKeys[i], out var snapshot, out error))
                {
                    snapshotSet = null;
                    return false;
                }
                snapshotSet.Owners.Add(snapshot);
            }
            error = null;
            return true;
        }

        /// <summary>
        /// 校验现有成员关系和各板声明后恢复值；不创建或移除所有者。
        /// </summary>
        public bool TryRestoreSnapshotSet(BlackboardSnapshotSet snapshotSet, out string error)
        {
            if (!TryValidateSnapshotSet(snapshotSet, out error)) return false;

            var byOwner = new Dictionary<long, BlackboardSnapshot>();
            var snapshots = snapshotSet.Owners ?? new List<BlackboardSnapshot>();
            for (var i = 0; i < snapshots.Count; i++) byOwner.Add(snapshots[i].OwnerKey, snapshots[i]);
            foreach (var owner in byOwner)
            {
                if (!TryRestoreSnapshot(owner.Key, owner.Value, out error)) return false;
            }
            error = null;
            return true;
        }

        /// <summary>
        /// 只读检查快照版本、所有者成员及各板声明，不导入值。
        /// </summary>
        public bool TryValidateSnapshotSet(BlackboardSnapshotSet snapshotSet, out string error)
        {
            error = null;
            if (snapshotSet == null)
            {
                error = "Blackboard snapshot set is required.";
                return false;
            }
            if (snapshotSet.Version != BlackboardSnapshotSet.CurrentVersion)
            {
                error = $"Unsupported Blackboard snapshot set version {snapshotSet.Version}. expected={BlackboardSnapshotSet.CurrentVersion}.";
                return false;
            }

            var snapshots = snapshotSet.Owners ?? new List<BlackboardSnapshot>();
            if (snapshots.Count != _owners.Count)
            {
                error = $"Active Blackboard owner set mismatch. expected={_owners.Count} actual={snapshots.Count}.";
                return false;
            }

            var byOwner = new Dictionary<long, BlackboardSnapshot>();
            for (var i = 0; i < snapshots.Count; i++)
            {
                var snapshot = snapshots[i];
                if (snapshot == null || snapshot.Version != BlackboardSnapshot.CurrentVersion ||
                    !byOwner.TryAdd(snapshot.OwnerKey, snapshot))
                {
                    error = "Blackboard snapshot set contains duplicate, missing, or unsupported owner snapshots.";
                    return false;
                }
                if (!_owners.ContainsKey(snapshot.OwnerKey))
                {
                    error = $"Active Blackboard owner set mismatch. ownerKey={snapshot.OwnerKey} is not active.";
                    return false;
                }
            }

            foreach (var owner in _owners)
            {
                if (!byOwner.ContainsKey(owner.Key))
                {
                    error = $"Active Blackboard owner set mismatch. ownerKey={owner.Key} is missing from snapshot.";
                    return false;
                }
            }

            foreach (var owner in byOwner)
            {
                if (!ValidateSnapshotForOwner(owner.Key, owner.Value, out error)) return false;
            }

            return true;
        }

        private bool ValidateSnapshotForOwner(long ownerKey, BlackboardSnapshot snapshot, out string error)
        {
            error = null;
            if (snapshot.OwnerKey != ownerKey)
            {
                error = $"Blackboard snapshot owner mismatch. expected={ownerKey} actual={snapshot.OwnerKey}.";
                return false;
            }
            if (!_owners.TryGetValue(ownerKey, out var resolver) || !(resolver is IBlackboardSnapshotResolver snapshotResolver))
            {
                error = $"Owner Blackboard resolver was not found or does not support snapshots. ownerKey={ownerKey}.";
                return false;
            }
            var boards = snapshot.Boards ?? new List<BlackboardSnapshotBoard>();
            if (boards.Count != _plans.Count)
            {
                error = $"Blackboard snapshot board count mismatch. ownerKey={ownerKey} expected={_plans.Count} actual={boards.Count}.";
                return false;
            }
            var byId = new Dictionary<int, BlackboardSnapshotBoard>();
            for (var i = 0; i < boards.Count; i++)
            {
                var board = boards[i];
                if (board == null || !byId.TryAdd(board.BoardId, board))
                {
                    error = $"Blackboard snapshot contains duplicate or missing board entries. ownerKey={ownerKey}.";
                    return false;
                }
            }
            for (var i = 0; i < _plans.Count; i++)
            {
                var plan = _plans[i];
                if (!byId.TryGetValue(plan.BoardId, out var board) || !snapshotResolver.ValidateSnapshot(board, out error))
                {
                    error = error ?? $"Blackboard snapshot is missing boardId={plan.BoardId}. ownerKey={ownerKey}.";
                    return false;
                }
            }
            error = null;
            return true;
        }
    }
}

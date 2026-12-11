using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 显式选择允许恢复指定所有者的成员关系；普通快照恢复仍要求所有者集合一致。
    /// </summary>
    public interface IOwnerBlackboardMembershipSnapshotStore
    {
        /// <summary>
        /// 用调用方明确允许变更成员关系的所有者键准备恢复；准备阶段不替换现有黑板。
        /// </summary>
        bool TryPrepareMembershipRestore(BlackboardSnapshotSet snapshot, IReadOnlyCollection<long> mutableOwnerKeys,
            out IOwnerBlackboardMembershipRestorePlan plan, out string error);
    }

    /// <summary>
    /// 由同一存储准备并应用的恢复方案；不能视作可跨存储重放的快照。
    /// </summary>
    public interface IOwnerBlackboardMembershipRestorePlan
    {
        /// <summary>
        /// 尝试应用准备好的恢复方案；存储成员或初始化模板变化后需重新准备。
        /// </summary>
        bool TryApply(out string error);
    }

    /// <remarks>
    /// 此部分负责允许变更成员关系的恢复入口，不改变普通快照恢复的约束。
    /// </remarks>
    public sealed partial class OwnerBlackboardStore
    {
        /// <summary>
        /// 复制目标快照并预校验目标模板。许可集合只控制所有者的创建和移除，
        /// 不限制保留所有者的黑板值更新。
        /// </summary>
        public bool TryPrepareMembershipRestore(BlackboardSnapshotSet snapshot, IReadOnlyCollection<long> mutableOwnerKeys,
            out IOwnerBlackboardMembershipRestorePlan plan, out string error)
        {
            plan = null;
            error = null;
            if (snapshot == null || snapshot.Version != BlackboardSnapshotSet.CurrentVersion || mutableOwnerKeys == null)
            {
                error = "Invalid Blackboard membership restore request.";
                return false;
            }

            var target = snapshot.CopyDetached();
            var allowed = new HashSet<long>(mutableOwnerKeys);
            if (allowed.Contains(0)) { error = "Owner key zero is invalid."; return false; }
            var targetKeys = new HashSet<long>();
            var staged = new OwnerBlackboardStore(_fallback);
            staged.Configure(_plans);
            foreach (var owner in target.Owners ?? new List<BlackboardSnapshot>())
            {
                if (owner == null || owner.OwnerKey == 0 || owner.Version != BlackboardSnapshot.CurrentVersion ||
                    !targetKeys.Add(owner.OwnerKey))
                {
                    error = "Duplicate, invalid, or unsupported Blackboard owner snapshot.";
                    return false;
                }
                if (!_owners.ContainsKey(owner.OwnerKey) && !allowed.Contains(owner.OwnerKey))
                {
                    error = $"Membership restore cannot create protected owner {owner.OwnerKey}.";
                    return false;
                }

                /*
                 * 即使所有者保留，也用当前模板在独立存储中校验目标值，避免预检改动现有黑板。
                 */
                staged.GetOrCreate(owner.OwnerKey);
                if (!staged.TryRestoreSnapshot(owner.OwnerKey, owner, out error)) return false;
                if (_owners.ContainsKey(owner.OwnerKey) && !ValidateSnapshotForOwner(owner.OwnerKey, owner, out error))
                    return false;
            }
            foreach (var key in _owners.Keys)
                if (!targetKeys.Contains(key) && !allowed.Contains(key))
                {
                    error = $"Membership restore cannot remove protected owner {key}.";
                    return false;
                }

            plan = new MembershipRestorePlan(this, target, staged);
            return true;
        }

        /// <summary>
        /// 保存预检所需的成员、模板和暂存板；应用时再次检查存储没有过期。
        /// </summary>
        private sealed class MembershipRestorePlan : IOwnerBlackboardMembershipRestorePlan
        {
            private readonly OwnerBlackboardStore _store;
            private readonly BlackboardSnapshotSet _target;
            private readonly OwnerBlackboardStore _staged;
            private readonly Dictionary<long, IBlackboardResolver> _originalOwners;
            private readonly List<BlackboardInitializationPlan> _originalPlans;
            private readonly BlackboardInitializationTemplateSnapshot _originalTemplate;
            private bool _consumed;

            public MembershipRestorePlan(OwnerBlackboardStore store, BlackboardSnapshotSet target, OwnerBlackboardStore staged)
            {
                _store = store;
                _target = target;
                _staged = staged;
                _originalOwners = new Dictionary<long, IBlackboardResolver>(store._owners);
                _originalPlans = store._plans;
                _originalTemplate = new BlackboardInitializationTemplateSnapshot(store._plans);
            }

            public bool TryApply(out string error)
            {
                error = null;
                if (_consumed || !ReferenceEquals(_originalPlans, _store._plans) ||
                    !_originalTemplate.Matches(_store._plans) ||
                    _originalOwners.Count != _store._owners.Count)
                {
                    error = "Blackboard membership restore plan is consumed or stale.";
                    return false;
                }
                _consumed = true;
                foreach (var pair in _originalOwners)
                    if (!_store._owners.TryGetValue(pair.Key, out var current) || !ReferenceEquals(current, pair.Value))
                    {
                        error = $"Blackboard membership changed after prepare. owner={pair.Key}.";
                        return false;
                    }

                /*
                 * 在实际写入前才记录回退基线，使准备与应用之间的正常值变化不会被错当成旧基线。
                 */
                if (!_store.TryCaptureSnapshotSet(out var backup, out error)) return false;
                try
                {
                    foreach (var owner in _target.Owners ?? new List<BlackboardSnapshot>())
                    {
                        if (_originalOwners.ContainsKey(owner.OwnerKey) &&
                            !_store.TryRestoreSnapshot(owner.OwnerKey, owner, out error))
                            throw new InvalidOperationException(error);
                    }
                    /*
                     * 保留现存解析器和黑板的对象身份，避免仍持有这些引用的订阅与存储脱节。
                     */
                    foreach (var key in _originalOwners.Keys)
                        if (!_staged._owners.ContainsKey(key)) _store._owners.Remove(key);
                    foreach (var pair in _staged._owners)
                        if (!_store._owners.ContainsKey(pair.Key)) _store._owners.Add(pair.Key, pair.Value);
                    return true;
                }
                catch (Exception failure)
                {
                    _store._owners.Clear();
                    foreach (var pair in _originalOwners) _store._owners.Add(pair.Key, pair.Value);
                    if (!_store.TryRestoreSnapshotSet(backup, out var compensationError))
                        throw new InvalidOperationException("Blackboard membership restore and compensation failed: " + compensationError, failure);
                    error = "Blackboard membership restore failed; previous state restored. " + failure.Message;
                    return false;
                }
            }
        }
    }
}

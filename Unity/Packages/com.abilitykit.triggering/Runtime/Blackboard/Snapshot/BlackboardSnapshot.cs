using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 标识快照条目选用的值槽；仅在条目存在值时参与还原。
    /// </summary>
    public enum BlackboardSnapshotValueKind
    {
        /// <summary>
        /// 值存储在整数槽。
        /// </summary>
        Int = 0,
        /// <summary>
        /// 值存储在布尔槽。
        /// </summary>
        Bool = 1,
        /// <summary>
        /// 值存储在单精度槽。
        /// </summary>
        Float = 2,
        /// <summary>
        /// 值存储在双精度槽。
        /// </summary>
        Double = 3,
        /// <summary>
        /// 值存储在字符串槽。
        /// </summary>
        String = 4
    }

    /// <summary>
    /// 单个所有者的黑板值快照；不包含订阅或运行时解析器。
    /// </summary>
    [Serializable]
    public sealed class BlackboardSnapshot
    {
        /// <summary>
        /// 该单所有者快照定义的当前格式版本。
        /// </summary>
        public const int CurrentVersion = 1;

        /// <summary>
        /// 当前实例声明的格式版本，由读取方校验。
        /// </summary>
        public int Version = CurrentVersion;
        /// <summary>
        /// 这些黑板所属的运行时所有者键。
        /// </summary>
        public long OwnerKey;
        /// <summary>
        /// 按黑板 ID 区分的值记录，不用于创建任意结构的新黑板。
        /// </summary>
        public List<BlackboardSnapshotBoard> Boards = new List<BlackboardSnapshotBoard>();
    }

    /// <summary>
    /// 多个所有者的快照集合；是否允许变动所有者集合由恢复入口决定。
    /// </summary>
    [Serializable]
    public sealed class BlackboardSnapshotSet
    {
        /// <summary>
        /// 快照集合使用的当前格式版本。
        /// </summary>
        public const int CurrentVersion = BlackboardSnapshot.CurrentVersion;

        /// <summary>
        /// 集合声明的格式版本，与各所有者记录的版本分别校验。
        /// </summary>
        public int Version = CurrentVersion;
        /// <summary>
        /// 由恢复入口校验的所有者记录列表。
        /// </summary>
        public List<BlackboardSnapshot> Owners = new List<BlackboardSnapshot>();

        internal BlackboardSnapshotSet CopyDetached()
        {
            /*
             * 保留输入中的空集合引用和空条目，由现有还原校验决定是否接受。
             */
            var copy = new BlackboardSnapshotSet
            {
                Version = Version,
                Owners = Owners == null ? null! : new List<BlackboardSnapshot>(Owners.Count)
            };
            if (Owners == null) return copy;

            foreach (var owner in Owners)
                copy.Owners.Add(CopyOwner(owner));
            return copy;
        }

        private static BlackboardSnapshot CopyOwner(BlackboardSnapshot owner)
        {
            if (owner == null) return null!;
            var copy = new BlackboardSnapshot
            {
                Version = owner.Version,
                OwnerKey = owner.OwnerKey,
                Boards = owner.Boards == null ? null! : new List<BlackboardSnapshotBoard>(owner.Boards.Count)
            };
            if (owner.Boards == null) return copy;

            foreach (var board in owner.Boards)
            {
                copy.Boards.Add(board == null ? null! : new BlackboardSnapshotBoard
                {
                    BoardId = board.BoardId,
                    Entries = board.Entries == null ? null! : new List<BlackboardSnapshotEntry>(board.Entries)
                });
            }
            return copy;
        }
    }

    /// <summary>
    /// 一个黑板的已声明键及对应值；未赋值键也可以有快照条目。
    /// </summary>
    [Serializable]
    public sealed class BlackboardSnapshotBoard
    {
        /// <summary>
        /// 在所有者范围内标识目标黑板。
        /// </summary>
        public int BoardId;
        /// <summary>
        /// 该黑板的键条目；恢复时按键声明校验，不依赖列表顺序。
        /// </summary>
        public List<BlackboardSnapshotEntry> Entries = new List<BlackboardSnapshotEntry>();
    }

    /// <summary>
    /// 一个键的快照；依据值类型判别字段读取对应槽，不组合多个槽的内容。
    /// </summary>
    [Serializable]
    public struct BlackboardSnapshotEntry
    {
        /// <summary>
        /// 目标黑板内的键标识。
        /// </summary>
        public int KeyId;
        /// <summary>
        /// 捕获时的声明类型，用于检查恢复目标是否匹配。
        /// </summary>
        public BlackboardKeyType Type;
        /// <summary>
        /// 区分未赋值与已存入默认值或空字符串引用。
        /// </summary>
        public bool HasValue;
        /// <summary>
        /// 有值时用于选择下方唯一有效的槽。
        /// </summary>
        public BlackboardSnapshotValueKind ValueKind;
        /// <summary>
        /// 整数类型条目的值。
        /// </summary>
        public int IntValue;
        /// <summary>
        /// 布尔类型条目的值。
        /// </summary>
        public bool BoolValue;
        /// <summary>
        /// 单精度类型条目的值。
        /// </summary>
        public float FloatValue;
        /// <summary>
        /// 双精度类型条目的值。
        /// </summary>
        public double DoubleValue;
        /// <summary>
        /// 字符串类型条目的值，可以为空。
        /// </summary>
        public string StringValue;

        /// <summary>
        /// 保留键标识与声明类型，但不把值槽的默认值视为已赋值。
        /// </summary>
        public static BlackboardSnapshotEntry Missing(int keyId, BlackboardKeyType type)
        {
            return new BlackboardSnapshotEntry
            {
                KeyId = keyId,
                Type = type,
                HasValue = false
            };
        }
    }

    /// <summary>
    /// 供所有者存储捕获、校验及还原黑板值；成员关系和模板由上层管理。
    /// </summary>
    public interface IBlackboardSnapshotParticipant
    {
        /// <summary>
        /// 读取当前值并标上调用方指定的黑板 ID，不修改运行时黑板。
        /// </summary>
        bool TryCaptureSnapshot(int boardId, out BlackboardSnapshotBoard snapshot, out string error);
        /// <summary>
        /// 判断快照能否应用到当前黑板，不修改当前值。
        /// </summary>
        bool ValidateSnapshot(BlackboardSnapshotBoard snapshot, out string error);
        /// <summary>
        /// 将快照值应用到当前黑板；返回失败原因供上层处理。
        /// </summary>
        bool TryRestoreSnapshot(BlackboardSnapshotBoard snapshot, out string error);
    }
}

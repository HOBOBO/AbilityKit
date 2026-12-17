using System;
using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 定义从一个运行时快照版本升级到更高版本的迁移步骤。
    /// </summary>
    public interface RuntimeSnapshotMigrator
    {
        /// <summary>
        /// 此步骤接受的快照版本。
        /// </summary>
        int FromVersion { get; }
        /// <summary>
        /// 此步骤必须产出的更高快照版本。
        /// </summary>
        int ToVersion { get; }
        /// <summary>
        /// 将输入转换为 <see cref="ToVersion"/> 指定版本的非空快照。
        /// </summary>
        TreeRuntimeSnapshot Migrate(TreeRuntimeSnapshot snapshot);
    }

    /// <summary>
    /// 按源版本查找并依次应用迁移步骤，将运行时快照升级到指定版本。
    /// </summary>
    public sealed class RuntimeSnapshotMigrationRegistry
    {
        private readonly Dictionary<int, RuntimeSnapshotMigrator> _migrators = new();

        /// <summary>
        /// 树运行时执行快照验证和恢复时使用的全局迁移注册表。
        /// </summary>
        public static RuntimeSnapshotMigrationRegistry Global { get; } = new();

        /// <summary>
        /// 注册升级步骤；同一源版本已有步骤时覆盖，不接受空迁移器或非递增的版本对。
        /// </summary>
        public void Register(RuntimeSnapshotMigrator migrator)
        {
            if (migrator == null) throw new ArgumentNullException(nameof(migrator));
            if (migrator.ToVersion <= migrator.FromVersion)
                throw new ArgumentException("BT snapshot migrators must move to a newer version.", nameof(migrator));
            _migrators[migrator.FromVersion] = migrator;
        }

        /// <summary>
        /// 将快照升级到树运行时当前支持的版本；已经匹配时原样返回。
        /// </summary>
        public TreeRuntimeSnapshot MigrateToCurrent(TreeRuntimeSnapshot snapshot)
            => Migrate(snapshot, TreeRuntimeSnapshot.CurrentSnapshotVersion);

        /// <summary>
        /// 沿已注册的路径升级至目标版本，不支持降级。
        /// 缺少步骤、步骤越过目标版本或产出不符合约定时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        public TreeRuntimeSnapshot Migrate(TreeRuntimeSnapshot snapshot, int targetVersion)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var current = snapshot;
            while (current.SnapshotVersion < targetVersion)
            {
                if (!_migrators.TryGetValue(current.SnapshotVersion, out var migrator)
                    || migrator.ToVersion > targetVersion)
                {
                    throw new InvalidOperationException(
                        $"Unsupported BT runtime snapshot version '{current.SnapshotVersion}'.");
                }
                current = migrator.Migrate(current)
                    ?? throw new InvalidOperationException(
                        $"BT runtime snapshot migrator from version {migrator.FromVersion} returned null.");
                if (current.SnapshotVersion != migrator.ToVersion)
                {
                    throw new InvalidOperationException(
                        $"BT runtime snapshot migrator from version {migrator.FromVersion} returned version {current.SnapshotVersion}, expected {migrator.ToVersion}.");
                }
            }

            if (current.SnapshotVersion != targetVersion)
                throw new InvalidOperationException(
                    $"Unsupported BT runtime snapshot version '{current.SnapshotVersion}'.");
            return current;
        }
    }
}

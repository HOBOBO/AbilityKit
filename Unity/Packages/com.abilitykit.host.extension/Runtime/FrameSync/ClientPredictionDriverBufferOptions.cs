using System;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 以位标记选择预测驱动器可装配的历史缓冲，不选择宿主的同步模式。
    /// </summary>
    [Flags]
    public enum ClientPredictionDriverBufferFeatures
    {
        /// <summary>
        /// 不启用任何可选历史缓冲。
        /// </summary>
        None = 0,
        /// <summary>
        /// 保存已应用的逐帧输入，用于本地预测恢复。
        /// </summary>
        AppliedInputHistory = 1 << 0,
        /// <summary>
        /// 保存权威帧输入历史。
        /// </summary>
        AuthoritativeInputHistory = 1 << 1,
        /// <summary>
        /// 保存本地预测状态的逐帧哈希。
        /// </summary>
        PredictedStateHashHistory = 1 << 2,
        /// <summary>
        /// 保存权威状态的逐帧哈希，等待同帧比较。
        /// </summary>
        AuthoritativeStateHashHistory = 1 << 3,
        /// <summary>
        /// 允许装配本地回滚检查点历史。
        /// </summary>
        RollbackSnapshots = 1 << 4,
        /// <summary>
        /// 包含目前定义的所有缓冲功能位。
        /// </summary>
        All = AppliedInputHistory
            | AuthoritativeInputHistory
            | PredictedStateHashHistory
            | AuthoritativeStateHashHistory
            | RollbackSnapshots
    }

    /// <summary>
    /// 指定预测驱动器装配哪些历史缓冲及各自容量；启用缓冲不保证世界具备恢复能力。
    /// </summary>
    public sealed class ClientPredictionDriverBufferOptions
    {
        /// <summary>
        /// 默认历史容量，按各缓冲的独立条目计数。
        /// </summary>
        public const int DefaultCapacity = 240;

        /// <summary>
        /// 保存功能开关和容量；未知功能位或已启用历史的非正容量会抛出异常。
        /// </summary>
        public ClientPredictionDriverBufferOptions(
            ClientPredictionDriverBufferFeatures features,
            int inputHistoryCapacity = DefaultCapacity,
            int stateHashHistoryCapacity = DefaultCapacity,
            int rollbackSnapshotCapacity = DefaultCapacity)
        {
            if ((features & ~ClientPredictionDriverBufferFeatures.All) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(features));
            }

            ValidateCapacity(
                features,
                ClientPredictionDriverBufferFeatures.AppliedInputHistory,
                inputHistoryCapacity,
                nameof(inputHistoryCapacity));
            ValidateCapacity(
                features,
                ClientPredictionDriverBufferFeatures.AuthoritativeInputHistory,
                inputHistoryCapacity,
                nameof(inputHistoryCapacity));
            ValidateCapacity(
                features,
                ClientPredictionDriverBufferFeatures.PredictedStateHashHistory,
                stateHashHistoryCapacity,
                nameof(stateHashHistoryCapacity));
            ValidateCapacity(
                features,
                ClientPredictionDriverBufferFeatures.AuthoritativeStateHashHistory,
                stateHashHistoryCapacity,
                nameof(stateHashHistoryCapacity));
            ValidateCapacity(
                features,
                ClientPredictionDriverBufferFeatures.RollbackSnapshots,
                rollbackSnapshotCapacity,
                nameof(rollbackSnapshotCapacity));

            Features = features;
            InputHistoryCapacity = inputHistoryCapacity;
            StateHashHistoryCapacity = stateHashHistoryCapacity;
            RollbackSnapshotCapacity = rollbackSnapshotCapacity;
        }

        /// <summary>
        /// 启用所有历史缓冲并使用默认容量的共享配置。
        /// </summary>
        public static ClientPredictionDriverBufferOptions Default { get; } =
            new ClientPredictionDriverBufferOptions(ClientPredictionDriverBufferFeatures.All);

        /// <summary>
        /// 所有可选历史缓冲均关闭，容量均为零的共享配置。
        /// </summary>
        public static ClientPredictionDriverBufferOptions Disabled { get; } =
            new ClientPredictionDriverBufferOptions(
                ClientPredictionDriverBufferFeatures.None,
                inputHistoryCapacity: 0,
                stateHashHistoryCapacity: 0,
                rollbackSnapshotCapacity: 0);

        /// <summary>
        /// 未启用回滚时返回禁用配置；启用时配置输入历史和回滚检查点，并按需配置哈希历史。
        /// 非正容量回退到默认值。
        /// </summary>
        public static ClientPredictionDriverBufferOptions CreateDefault(
            bool enableRollback,
            bool enableStateHashReconciliation,
            int capacity = DefaultCapacity)
        {
            if (!enableRollback)
            {
                return Disabled;
            }

            var features = ClientPredictionDriverBufferFeatures.AppliedInputHistory
                | ClientPredictionDriverBufferFeatures.AuthoritativeInputHistory
                | ClientPredictionDriverBufferFeatures.RollbackSnapshots;
            if (enableStateHashReconciliation)
            {
                features |= ClientPredictionDriverBufferFeatures.PredictedStateHashHistory
                    | ClientPredictionDriverBufferFeatures.AuthoritativeStateHashHistory;
            }

            if (capacity <= 0)
            {
                capacity = DefaultCapacity;
            }

            return new ClientPredictionDriverBufferOptions(
                features,
                inputHistoryCapacity: capacity,
                stateHashHistoryCapacity: capacity,
                rollbackSnapshotCapacity: capacity);
        }

        /// <summary>
        /// 所选功能位的集合；实际装配还由驱动器及相关服务决定。
        /// </summary>
        public ClientPredictionDriverBufferFeatures Features { get; }

        /// <summary>
        /// 每种输入历史各自的帧条目容量。
        /// </summary>
        public int InputHistoryCapacity { get; }

        /// <summary>
        /// 每种哈希历史各自的帧条目容量。
        /// </summary>
        public int StateHashHistoryCapacity { get; }

        /// <summary>
        /// 回滚历史的检查点条目容量，不等于可恢复的帧跨度。
        /// </summary>
        public int RollbackSnapshotCapacity { get; }

        /// <summary>
        /// 检查给定位是否全部启用；空位掩码始终匹配。
        /// </summary>
        public bool Has(ClientPredictionDriverBufferFeatures feature)
        {
            return (Features & feature) == feature;
        }

        private static void ValidateCapacity(
            ClientPredictionDriverBufferFeatures features,
            ClientPredictionDriverBufferFeatures feature,
            int capacity,
            string parameterName)
        {
            if ((features & feature) != 0 && capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Network.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 当前客户端预测是否补演历史输入，不决定共享世界的同步模式。
    /// </summary>
    internal enum ClientPredictionReplayMode
    {
        /// <summary>
        /// 按正常路径消费确认帧或预测帧。
        /// </summary>
        Normal = 0,
        /// <summary>
        /// 正在补演恢复点之后的输入。
        /// </summary>
        Replaying = 1,
    }

    /// <summary>
    /// 每世界预测上下文；运行依赖、推进数据、历史和诊断按归属集中保存。
    /// </summary>
    internal sealed class ClientPredictionWorldContext
    {
        public readonly RuntimeBindings Bindings = new RuntimeBindings();
        public readonly ProgressState Progress = new ProgressState();
        public readonly InputsState Inputs = new InputsState();
        public readonly ReconciliationState Reconciliation = new ReconciliationState();
        public readonly ReplayState Replay = new ReplayState();
        public readonly WindowState Window = new WindowState();

        /// <summary>
        /// 运行依赖与待提交句柄，不参与业务快照。
        /// </summary>
        internal sealed class RuntimeBindings
        {
            public IWorld World;
            public IWorldInputSink InputSink;
            public IWorldSettledInputSink SettledInputSink;
            public IConsumableRemoteFrameSource<PlayerInputCommand[]> PendingSettlement;
            public IWorldSettledTimelineSink SettledTimeline;
            public IWorldSettledFrameUpdate PendingSettledUpdate;
            public IConsumableRemoteFrameSource<WorldSettledInputFrame> PendingSettledSource;
            public IFrameTimeAligner FrameTime;
            public RollbackCoordinator Rollback;
            public Func<FrameIndex, WorldStateHash> ComputeHash;
            public ClientPredictionReconciler Reconciler;
        }

        /// <summary>
        /// 当前世界的推进游标与失败门禁。
        /// </summary>
        internal sealed class ProgressState
        {
            public FrameIndex ConfirmedFrame;
            public FrameIndex PredictedFrame;
            public FrameIndex PredictedBeforeTick;
            public FrameIndex ConfirmedBeforeTick;
            public bool RollbackFaulted;
            public int CaptureCounter;
            public FrameIndex LastProcessedRollbackFrame;
        }

        /// <summary>
        /// 帧同步输入历史和仍待处理的输入数据，不保存权威实体状态。
        /// </summary>
        internal sealed class InputsState
        {
            public InputHistoryRingBuffer RawPredictionInputs;
            public WorldSettledInputFrame PendingSettledFrame;
            public SortedDictionary<int, List<LocalPlayerInputEvent>> PendingLocalInputs;
            public InputHistoryRingBuffer AppliedInputs;
            public InputHistoryRingBuffer AuthoritativeInputs;
        }

        /// <summary>
        /// 哈希对账历史与启用状态，不代表回滚恢复结果。
        /// </summary>
        internal sealed class ReconciliationState
        {
            public WorldStateHashRingBuffer PredictedHashes;
            public WorldStateHashRingBuffer AuthoritativeHashes;
            public WorldStateHashRingBuffer ComparedAuthoritativeHashes;
            public bool ReconcileEnabled;
        }

        /// <summary>
        /// 保存重演范围、等待游标与输入重演标记。
        /// </summary>
        internal sealed class ReplayState
        {
            public int ReplayWaitTicks;
            public int LastReplayWaitTargetFrame;
            public ClientPredictionReplayMode Mode;
            public bool InputReplayActive;
            public FrameIndex ReplayTo;
            public FrameIndex LastRollbackFrame;
            public FrameIndex LastMissingAppliedHistoryFrame;
        }

        /// <summary>
        /// 保存预测窗口计算的派生状态及逐世界诊断，不作为权威游标。
        /// </summary>
        internal sealed class WindowState
        {
            public bool HasBacklogEwma;
            public float BacklogEwma;
            public int BacklogRaw;
            public int PredictionWindow;
            public bool PredictionStalled;
            public long PredictionWindowStallsTotal;
            public int IdealFrameLimit;
            public bool IdealFrameStalled;
            public long IdealFrameStallsTotal;
            public bool IdealFrameCappedWindow;
        }
    }
}

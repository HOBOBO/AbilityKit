#nullable enable

using System;

namespace AbilityKit.Ability.Host.Extensions.Client.FrameSync
{
    /// <summary>
    /// 记录权威快照导入前后以及补演结束时的帧、哈希和待重演输入统计，不表示一次全量恢复成功。
    /// </summary>
    public readonly struct ClientPredictionReconciliationResult
    {
        /// <summary>
        /// 尚未产生对账记录时使用的全零统计，哈希匹配标志为假。
        /// </summary>
        public static readonly ClientPredictionReconciliationResult None = new ClientPredictionReconciliationResult(
            0,
            0u,
            0,
            0u,
            0u,
            false,
            0,
            0,
            0u,
            0,
            0,
            0);

        /// <summary>
        /// 由调用方提供的纠正前预测目标帧。
        /// </summary>
        public readonly int PredictedFrameBeforeCorrection;
        /// <summary>
        /// 由调用方提供的纠正前预测状态哈希。
        /// </summary>
        public readonly uint PredictedHashBeforeCorrection;
        /// <summary>
        /// 导入的权威快照所对应的帧号。
        /// </summary>
        public readonly int AuthoritativeFrame;
        /// <summary>
        /// 由调用方提供的权威状态哈希。
        /// </summary>
        public readonly uint AuthoritativeStateHash;
        /// <summary>
        /// 导入后、补演之前由调用方给出的本地状态哈希。
        /// </summary>
        public readonly uint ImportedStateHash;
        /// <summary>
        /// 权威与导入后哈希是否相等；不代表末帧或补演已验证。
        /// </summary>
        public readonly bool AuthoritativeHashMatched;
        /// <summary>
        /// 补演期间返回成功的步进次数。
        /// </summary>
        public readonly int ReplayTicks;
        /// <summary>
        /// 补演结束后读取的当前帧，可能尚未达到目标。
        /// </summary>
        public readonly int FinalFrame;
        /// <summary>
        /// 补演停止后在本地计算的状态哈希。
        /// </summary>
        public readonly uint FinalStateHash;
        /// <summary>
        /// 按确认边界裁剪之前保留的输入帧数。
        /// </summary>
        public readonly int PendingInputFramesBeforeCorrection;
        /// <summary>
        /// 移除严格早于确认边界的输入后保留的帧数。
        /// </summary>
        public readonly int PendingInputFramesAfterTrim;
        /// <summary>
        /// 补演结束时仍保存的输入帧数；提交本身不消费历史。
        /// </summary>
        public readonly int PendingInputFramesAfterReplay;

        /// <summary>
        /// 保存各阶段统计，不计算或校验哈希。
        /// </summary>
        public ClientPredictionReconciliationResult(
            int predictedFrameBeforeCorrection,
            uint predictedHashBeforeCorrection,
            int authoritativeFrame,
            uint authoritativeStateHash,
            uint importedStateHash,
            bool authoritativeHashMatched,
            int replayTicks,
            int finalFrame,
            uint finalStateHash,
            int pendingInputFramesBeforeCorrection,
            int pendingInputFramesAfterTrim,
            int pendingInputFramesAfterReplay)
        {
            PredictedFrameBeforeCorrection = predictedFrameBeforeCorrection;
            PredictedHashBeforeCorrection = predictedHashBeforeCorrection;
            AuthoritativeFrame = authoritativeFrame;
            AuthoritativeStateHash = authoritativeStateHash;
            ImportedStateHash = importedStateHash;
            AuthoritativeHashMatched = authoritativeHashMatched;
            ReplayTicks = replayTicks;
            FinalFrame = finalFrame;
            FinalStateHash = finalStateHash;
            PendingInputFramesBeforeCorrection = pendingInputFramesBeforeCorrection;
            PendingInputFramesAfterTrim = pendingInputFramesAfterTrim;
            PendingInputFramesAfterReplay = pendingInputFramesAfterReplay;
        }
    }

    /// <summary>
    /// 协调调用方已导入权威快照后的输入裁剪与补演；不负责快照导入、帧钟恢复或输入确认协议。
    /// </summary>
    public sealed class ClientPredictionReconciliationCoordinator<TInput>
    {
        private readonly ClientPredictionInputHistory<TInput> _inputHistory;

        /// <summary>
        /// 使用新建的本地输入历史，不需要外部存储。
        /// </summary>
        public ClientPredictionReconciliationCoordinator()
            : this(new ClientPredictionInputHistory<TInput>())
        {
        }

        /// <summary>
        /// 绑定非空的既有输入历史，之后的记录和裁剪都会作用于原实例。
        /// </summary>
        public ClientPredictionReconciliationCoordinator(ClientPredictionInputHistory<TInput> inputHistory)
        {
            _inputHistory = inputHistory ?? throw new ArgumentNullException(nameof(inputHistory));
        }

        /// <summary>
        /// 输入历史当前保留的不同帧数。
        /// </summary>
        public int PendingInputFrameCount => _inputHistory.Count;

        /// <summary>
        /// 清空输入历史，不恢复世界状态。
        /// </summary>
        public void Clear()
        {
            _inputHistory.Clear();
        }

        /// <summary>
        /// 按本地帧保存输入数组的浅副本，同帧命令按记录先后追加。
        /// </summary>
        public void RecordLocalInput(int frame, TInput[] inputs)
        {
            _inputHistory.Record(frame, inputs);
        }

        /// <summary>
        /// 在调用方完成快照导入后，同步裁剪早于给定帧边界的输入并请求补演到原预测目标。
        /// 汇报实际结束帧与哈希；回调失败时不撤回裁剪、提交或已推进的步数。
        /// </summary>
        public ClientPredictionReconciliationResult ReconcileAfterAuthoritativeSnapshot(
            int replayTargetFrame,
            uint predictedHashBeforeCorrection,
            int authoritativeFrame,
            uint authoritativeStateHash,
            uint importedStateHash,
            int confirmedFrame,
            Func<int> getCurrentFrame,
            Func<uint> computeStateHash,
            Func<int, TInput[], int> submitInput,
            Func<bool> stepFrame)
        {
            if (getCurrentFrame == null) throw new ArgumentNullException(nameof(getCurrentFrame));
            if (computeStateHash == null) throw new ArgumentNullException(nameof(computeStateHash));
            if (submitInput == null) throw new ArgumentNullException(nameof(submitInput));
            if (stepFrame == null) throw new ArgumentNullException(nameof(stepFrame));

            var pendingBeforeCorrection = _inputHistory.Count;
            _inputHistory.TrimBefore(confirmedFrame);
            var pendingAfterTrim = _inputHistory.Count;

            var replay = _inputHistory.ReplayTo(
                replayTargetFrame,
                getCurrentFrame,
                submitInput,
                stepFrame);

            var finalStateHash = computeStateHash();
            return new ClientPredictionReconciliationResult(
                replayTargetFrame,
                predictedHashBeforeCorrection,
                authoritativeFrame,
                authoritativeStateHash,
                importedStateHash,
                authoritativeStateHash == importedStateHash,
                replay.ReplayTicks,
                replay.FinalFrame,
                finalStateHash,
                pendingBeforeCorrection,
                pendingAfterTrim,
                _inputHistory.Count);
        }
    }
}

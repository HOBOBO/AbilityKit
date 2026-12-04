// 仅用于联机回滚验收：延后交付真实 TCP 结算记录，不改输入、帧号或服务器时钟。
internal sealed class MobaPredictionDeliveryGate(int correctionFrame, int predictedThrough)
{
    internal int CorrectionFrame { get; } = correctionFrame;
    internal int PredictedThrough { get; } = predictedThrough >= correctionFrame
        ? predictedThrough : throw new ArgumentOutOfRangeException(nameof(predictedThrough));
    internal int? ReleasedAtPredictedFrame { get; private set; }
    internal int HeldFrames { get; private set; }

    internal int MaximumDeliverableFrame(int predictedFrame, bool replaying)
    {
        if (ReleasedAtPredictedFrame == null && !replaying && predictedFrame >= PredictedThrough)
            ReleasedAtPredictedFrame = predictedFrame;
        return ReleasedAtPredictedFrame.HasValue ? int.MaxValue : CorrectionFrame - 1;
    }

    internal void RecordHeldFrame() => HeldFrames++;
}

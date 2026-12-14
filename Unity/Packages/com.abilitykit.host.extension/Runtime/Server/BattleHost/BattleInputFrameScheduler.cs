namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 区分输入帧的调度结果；是否接收应以结果的接收标志为准。
    /// </summary>
    public enum BattleInputAcceptStatus
    {
        /// <summary>
        /// 按请求帧接受，无须改写帧号。
        /// </summary>
        Accepted = 0,
        /// <summary>
        /// 请求未落后于当前帧，但早于输入延迟界限，被移到该界限。
        /// </summary>
        RemappedTooEarly = 1,
        /// <summary>
        /// 请求落后于当前帧，按配置改写或拒绝。
        /// </summary>
        RemappedLate = 2,
        /// <summary>
        /// 请求帧或当前帧为负数，未接受。
        /// </summary>
        RejectedInvalidFrame = 3,
        /// <summary>
        /// 请求帧超过允许的超前上限，未接受。
        /// </summary>
        RejectedTooFarFuture = 4
    }

    /// <summary>
    /// 记录一次帧调度的决定，不表示命令已入队、执行或确认。
    /// </summary>
    public readonly struct BattleInputFrameScheduleResult
    {
        /// <summary>
        /// 是否允许按结果帧号接收输入。
        /// </summary>
        public readonly bool Accepted;
        /// <summary>
        /// 输入原本请求的目标帧。
        /// </summary>
        public readonly int RequestedFrame;
        /// <summary>
        /// 接收时应使用的帧号；拒绝时保留原请求帧。
        /// </summary>
        public readonly int AcceptedFrame;
        /// <summary>
        /// 调度时使用的当前宿主帧号。
        /// </summary>
        public readonly int CurrentFrame;
        /// <summary>
        /// 本次判定使用的延迟帧数；非法帧拒绝时保留原始参数。
        /// </summary>
        public readonly int InputDelayFrames;
        /// <summary>
        /// 记录改写或拒绝原因，不单独作为接收依据。
        /// </summary>
        public readonly BattleInputAcceptStatus Status;

        /// <summary>
        /// 保存调度结果的各个字段，本构造方法不验证字段组合。
        /// </summary>
        public BattleInputFrameScheduleResult(
            bool accepted,
            int requestedFrame,
            int acceptedFrame,
            int currentFrame,
            int inputDelayFrames,
            BattleInputAcceptStatus status)
        {
            Accepted = accepted;
            RequestedFrame = requestedFrame;
            AcceptedFrame = acceptedFrame;
            CurrentFrame = currentFrame;
            InputDelayFrames = inputDelayFrames;
            Status = status;
        }
    }

    /// <summary>
    /// 配置迟到、过早请求的处理方式及请求帧的超前上限。
    /// </summary>
    public readonly struct BattleInputFrameSchedulerOptions
    {
        /// <summary>
        /// 默认将迟到和过早请求改写到延迟界限，允许请求最多超前一百二十帧。
        /// </summary>
        public static readonly BattleInputFrameSchedulerOptions Default = new BattleInputFrameSchedulerOptions(
            remapLateInputs: true,
            remapTooEarlyInputs: true,
            maxFutureLeadFrames: 120);

        /// <summary>
        /// 为真时改写落后于当前帧的请求，否则拒绝。
        /// </summary>
        public readonly bool RemapLateInputs;
        /// <summary>
        /// 为真时改写当前帧至延迟界限间的请求，否则保留原请求帧。
        /// </summary>
        public readonly bool RemapTooEarlyInputs;
        /// <summary>
        /// 原请求帧相对当前帧最多可超前的帧数，不约束改写后的结果帧。
        /// </summary>
        public readonly int MaxFutureLeadFrames;

        /// <summary>
        /// 保存改写策略；非正超前上限使用一百二十帧。
        /// </summary>
        public BattleInputFrameSchedulerOptions(bool remapLateInputs, bool remapTooEarlyInputs, int maxFutureLeadFrames)
        {
            RemapLateInputs = remapLateInputs;
            RemapTooEarlyInputs = remapTooEarlyInputs;
            MaxFutureLeadFrames = maxFutureLeadFrames > 0 ? maxFutureLeadFrames : 120;
        }
    }

    /// <summary>
    /// 只计算输入应被拒绝或放到哪一帧，不操作输入缓冲。
    /// </summary>
    public static class BattleInputFrameScheduler
    {
        /// <summary>
        /// 先拒绝非法帧和超前过多的原始请求，再按策略处理迟到和过早输入；负延迟按零处理。
        /// </summary>
        public static BattleInputFrameScheduleResult Schedule(
            int requestedFrame,
            int currentFrame,
            int inputDelayFrames,
            BattleInputFrameSchedulerOptions options)
        {
            if (requestedFrame < 0 || currentFrame < 0)
            {
                return new BattleInputFrameScheduleResult(
                    false,
                    requestedFrame,
                    requestedFrame,
                    currentFrame,
                    inputDelayFrames,
                    BattleInputAcceptStatus.RejectedInvalidFrame);
            }

            var delayFrames = inputDelayFrames > 0 ? inputDelayFrames : 0;
            var earliestFrame = currentFrame + delayFrames;
            var latestFrame = currentFrame + options.MaxFutureLeadFrames;

            if (requestedFrame > latestFrame)
            {
                return new BattleInputFrameScheduleResult(
                    false,
                    requestedFrame,
                    requestedFrame,
                    currentFrame,
                    delayFrames,
                    BattleInputAcceptStatus.RejectedTooFarFuture);
            }

            if (requestedFrame < currentFrame)
            {
                if (!options.RemapLateInputs)
                {
                    return new BattleInputFrameScheduleResult(
                        false,
                        requestedFrame,
                        requestedFrame,
                        currentFrame,
                        delayFrames,
                        BattleInputAcceptStatus.RemappedLate);
                }

                return new BattleInputFrameScheduleResult(
                    true,
                    requestedFrame,
                    earliestFrame,
                    currentFrame,
                    delayFrames,
                    BattleInputAcceptStatus.RemappedLate);
            }

            if (requestedFrame < earliestFrame)
            {
                if (!options.RemapTooEarlyInputs)
                {
                    return new BattleInputFrameScheduleResult(
                        true,
                        requestedFrame,
                        requestedFrame,
                        currentFrame,
                        delayFrames,
                        BattleInputAcceptStatus.Accepted);
                }

                return new BattleInputFrameScheduleResult(
                    true,
                    requestedFrame,
                    earliestFrame,
                    currentFrame,
                    delayFrames,
                    BattleInputAcceptStatus.RemappedTooEarly);
            }

            return new BattleInputFrameScheduleResult(
                true,
                requestedFrame,
                requestedFrame,
                currentFrame,
                delayFrames,
                BattleInputAcceptStatus.Accepted);
        }
    }
}

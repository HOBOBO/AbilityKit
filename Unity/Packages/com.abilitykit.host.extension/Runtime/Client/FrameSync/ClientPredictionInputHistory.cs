#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host.Extensions.Client.FrameSync
{
    /// <summary>
    /// 记录本次追赶的推进次数和结束位置，完成只表示到达目标帧。
    /// </summary>
    public readonly struct ClientPredictionReplayResult
    {
        /// <summary>
        /// 重演期间返回成功的步进次数。
        /// </summary>
        public readonly int ReplayTicks;
        /// <summary>
        /// 退出重演循环后从调用方读取的当前帧。
        /// </summary>
        public readonly int FinalFrame;
        /// <summary>
        /// 最终帧是否达到或超过请求的目标帧。
        /// </summary>
        public readonly bool Completed;

        /// <summary>
        /// 直接保存重演统计，不验证推进次数和最终帧的关系。
        /// </summary>
        public ClientPredictionReplayResult(int replayTicks, int finalFrame, bool completed)
        {
            ReplayTicks = replayTicks;
            FinalFrame = finalFrame;
            Completed = completed;
        }
    }

    /// <summary>
    /// 保存待重演的本地输入批次，按帧合并但不自动裁剪；需由调用方串行访问。
    /// </summary>
    public sealed class ClientPredictionInputHistory<TInput>
    {
        private readonly List<PendingInputFrame> _pendingInputs;

        /// <summary>
        /// 预分配帧列表；非正容量按三十二处理，该值不是历史上限。
        /// </summary>
        public ClientPredictionInputHistory(int capacity = 32)
        {
            _pendingInputs = new List<PendingInputFrame>(capacity > 0 ? capacity : 32);
        }

        /// <summary>
        /// 保存输入的不同帧数。
        /// </summary>
        public int Count => _pendingInputs.Count;

        /// <summary>
        /// 丢弃所有待重演输入，不改变调用方的当前帧。
        /// </summary>
        public void Clear()
        {
            _pendingInputs.Clear();
        }

        /// <summary>
        /// 忽略负帧及空批次，浅复制输入数组并按提交顺序追加到该帧。
        /// </summary>
        public void Record(int frame, TInput[] inputs)
        {
            if (frame < 0 || inputs == null || inputs.Length == 0)
            {
                return;
            }

            var copy = new TInput[inputs.Length];
            Array.Copy(inputs, copy, inputs.Length);

            for (int i = 0; i < _pendingInputs.Count; i++)
            {
                if (_pendingInputs[i].Frame == frame)
                {
                    _pendingInputs[i] = _pendingInputs[i].Append(copy);
                    return;
                }
            }

            _pendingInputs.Add(new PendingInputFrame(frame, copy));
        }

        /// <summary>
        /// 移除严格早于边界的帧，保留边界帧的输入。
        /// </summary>
        public void TrimBefore(int frameExclusive)
        {
            for (int i = _pendingInputs.Count - 1; i >= 0; i--)
            {
                if (_pendingInputs[i].Frame < frameExclusive)
                {
                    _pendingInputs.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// 同步提交指定帧的内部数组并返回回调报告的命令数，不从历史移除该帧。
        /// 回调不得更改借到的数组或重入修改历史，回调异常直接传播。
        /// </summary>
        public int SubmitFrame(int frame, Func<int, TInput[], int> submit)
        {
            if (submit == null)
            {
                throw new ArgumentNullException(nameof(submit));
            }

            var submitted = 0;
            for (int i = 0; i < _pendingInputs.Count; i++)
            {
                var pending = _pendingInputs[i];
                if (pending.Frame == frame)
                {
                    submitted += submit(frame, pending.Inputs);
                }
            }

            return submitted;
        }

        /// <summary>
        /// 在当前帧落后于目标时，先提交当前帧输入再尝试推进；推进返回假时停止。
        /// 调用方必须在成功步进后推进当前帧号；异常或未完成不撤回已提交输入和已执行步骤。
        /// </summary>
        public ClientPredictionReplayResult ReplayTo(int targetFrame, Func<int> getCurrentFrame, Func<int, TInput[], int> submit, Func<bool> stepFrame)
        {
            if (getCurrentFrame == null)
            {
                throw new ArgumentNullException(nameof(getCurrentFrame));
            }

            if (submit == null)
            {
                throw new ArgumentNullException(nameof(submit));
            }

            if (stepFrame == null)
            {
                throw new ArgumentNullException(nameof(stepFrame));
            }

            var replayTicks = 0;
            while (getCurrentFrame() < targetFrame)
            {
                var frame = getCurrentFrame();
                SubmitFrame(frame, submit);
                if (!stepFrame())
                {
                    break;
                }

                replayTicks++;
            }

            var finalFrame = getCurrentFrame();
            return new ClientPredictionReplayResult(replayTicks, finalFrame, finalFrame >= targetFrame);
        }

        /// <summary>
        /// 保存单个帧的本地输入，向同一帧追加时构造合并数组。
        /// </summary>
        private readonly struct PendingInputFrame
        {
            public readonly int Frame;
            public readonly TInput[] Inputs;

            public PendingInputFrame(int frame, TInput[] inputs)
            {
                Frame = frame;
                Inputs = inputs;
            }

            public PendingInputFrame Append(TInput[] inputs)
            {
                var merged = new TInput[Inputs.Length + inputs.Length];
                Array.Copy(Inputs, merged, Inputs.Length);
                Array.Copy(inputs, 0, merged, Inputs.Length, inputs.Length);
                return new PendingInputFrame(Frame, merged);
            }
        }
    }
}

using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 同步向世界提交当前帧的非空输入批次，并返回提交的命令数。
    /// </summary>
    public delegate int BattleInputSubmitter<in TInput>(int frame, IReadOnlyList<TInput> inputs);

    /// <summary>
    /// 按给定帧号、每秒帧数和秒级时间增量尝试推进世界，并报告是否推进。
    /// </summary>
    public delegate bool BattleWorldTicker(int frame, int tickRate, float deltaTime);

    /// <summary>
    /// 记录该次宿主推进的输入及世界结果，宿主递增帧号不等于世界推进成功。
    /// </summary>
    public readonly struct BattleTickResult
    {
        /// <summary>
        /// 本次尝试使用的帧号，而非递增后的下一帧号。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 从缓冲取出的输入条目数。
        /// </summary>
        public readonly int InputCount;
        /// <summary>
        /// 提交回调报告的命令数；无输入时为零。
        /// </summary>
        public readonly int CommandCount;
        /// <summary>
        /// 世界推进回调是否报告成功。
        /// </summary>
        public readonly bool WorldTicked;
        /// <summary>
        /// 正常推进路径中，无输入或提交回调返回正命令数时为真；不代表整个批次被确认。
        /// </summary>
        public readonly bool InputSubmitted;

        /// <summary>
        /// 保存此次推进的统计和结果标志，不检查字段组合。
        /// </summary>
        public BattleTickResult(
            int frame,
            int inputCount,
            int commandCount,
            bool worldTicked,
            bool inputSubmitted)
        {
            Frame = frame;
            InputCount = inputCount;
            CommandCount = commandCount;
            WorldTicked = worldTicked;
            InputSubmitted = inputSubmitted;
        }
    }

    /// <summary>
    /// 封装一次战斗宿主帧的取输入、提交和世界推进。
    /// </summary>
    public interface IBattleTickDriver<TInput>
    {
        /// <summary>
        /// 尝试推进当前宿主帧，分别报告输入提交及世界推进结果。
        /// </summary>
        BattleTickResult Tick(BattleHostState state, IBattleInputBuffer<TInput> inputBuffer);
    }

    /// <summary>
    /// 串行消费当前宿主帧的缓冲，并以固定步长调用世界推进回调。
    /// </summary>
    public sealed class BattleTickDriver<TInput> : IBattleTickDriver<TInput>
    {
        private readonly BattleInputSubmitter<TInput> _submitter;
        private readonly BattleWorldTicker _ticker;

        /// <summary>
        /// 绑定非空的提交与推进回调，不接管缓冲或世界。
        /// </summary>
        public BattleTickDriver(BattleInputSubmitter<TInput> submitter, BattleWorldTicker ticker)
        {
            _submitter = submitter ?? throw new ArgumentNullException(nameof(submitter));
            _ticker = ticker ?? throw new ArgumentNullException(nameof(ticker));
        }

        /// <summary>
        /// 未初始化时返回未推进结果；否则取出该帧并提交输入，再用频率的倒数秒推进。
        /// 推进回调正常返回时无论结果真假均递增宿主帧；回调异常传播且已取出的输入不回填。
        /// </summary>
        public BattleTickResult Tick(BattleHostState state, IBattleInputBuffer<TInput> inputBuffer)
        {
            if (state == null || !state.Initialized)
            {
                return new BattleTickResult(0, 0, 0, false, false);
            }

            var frame = state.Frame;
            var drained = inputBuffer != null
                ? inputBuffer.Drain(frame)
                : new BattleInputDrainResult<TInput>(frame, Array.Empty<TInput>());
            var inputs = drained.Inputs ?? Array.Empty<TInput>();
            var commandCount = inputs.Count > 0 ? _submitter(frame, inputs) : 0;
            var deltaTime = 1.0f / state.TickRate;
            var worldTicked = _ticker(frame, state.TickRate, deltaTime);

            state.AdvanceFrame();
            return new BattleTickResult(frame, inputs.Count, commandCount, worldTicked, inputs.Count == 0 || commandCount > 0);
        }
    }
}

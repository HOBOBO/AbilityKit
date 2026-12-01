using System;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 用固定秒步长推进离线录制事件的读取位置；不驱动权威模拟，实例不支持并发访问。
    /// </summary>
    public sealed class FixedStepReplayClock : IReplayClock
    {
        private readonly float _fixedDelta;
        private float _acc;
        private float _speed = 1f;
        private FrameIndex _frame;

        /// <summary>
        /// 创建从第零帧开始、速度为一倍的回放时钟。
        /// </summary>
        /// <param name="fixedDelta">每帧所需的秒数，必须为有限正数。</param>
        /// <exception cref="ArgumentOutOfRangeException">步长非正或非有限。</exception>
        public FixedStepReplayClock(float fixedDelta)
        {
            if (!float.IsFinite(fixedDelta) || fixedDelta <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(fixedDelta), fixedDelta, "Replay step must be finite and positive.");
            }

            _fixedDelta = fixedDelta;
        }

        /// <summary>
        /// 获取最近消费的帧，或最近一次重置指定的起始帧。
        /// </summary>
        public FrameIndex CurrentFrame => _frame;

        /// <summary>
        /// 获取或设置新输入时间的倍率；零倍不会新增时间，但已有余量仍可消费。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">倍率为负或非有限；保留之前的倍率。</exception>
        public float Speed
        {
            get => _speed;
            set
            {
                if (!float.IsFinite(value) || value < 0f)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Replay speed must be finite and non-negative.");
                }

                _speed = value;
            }
        }

        /// <summary>
        /// 将当前位置设为起始帧并清空余量，不改变速度；下次消费从后一帧开始。
        /// </summary>
        public void Reset(FrameIndex startFrame)
        {
            _acc = 0f;
            _frame = startFrame;
        }

        /// <summary>
        /// 累加有限非负秒数，最多消费一帧；时间不足时保留余量并返回 false。
        /// </summary>
        /// <param name="deltaTime">本次新增的未缩放秒数；传零只消费已有余量。</param>
        /// <param name="nextFrame">消费成功时为新帧；时间不足时为默认值。</param>
        /// <exception cref="ArgumentOutOfRangeException">时间输入无效、累积溢出或浮点精度不足以扣除步长；不改变状态。</exception>
        /// <exception cref="OverflowException">下一帧无法用帧索引表示；不改变状态。</exception>
        public bool TryConsume(float deltaTime, out FrameIndex nextFrame)
        {
            if (!float.IsFinite(deltaTime) || deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), deltaTime, "Elapsed time must be finite and non-negative.");
            }

            var accumulated = _acc + deltaTime * _speed;
            if (!float.IsFinite(accumulated))
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), deltaTime, "Accumulated replay time must be finite.");
            }

            if (accumulated < _fixedDelta)
            {
                _acc = accumulated;
                nextFrame = default;
                return false;
            }

            var remaining = accumulated - _fixedDelta;
            if (remaining == accumulated)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), deltaTime, "Replay step is too small to reduce the accumulated time.");
            }

            nextFrame = new FrameIndex(checked(_frame.Value + 1));
            _acc = remaining;
            _frame = nextFrame;
            return true;
        }
    }
}

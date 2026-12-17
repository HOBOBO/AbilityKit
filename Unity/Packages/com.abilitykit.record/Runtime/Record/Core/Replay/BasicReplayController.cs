using System;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 按回放时钟读取并顺序派发单条轨道的事件；不重建世界状态。
    /// </summary>
    public sealed class BasicReplayController : IReplayController
    {
        private readonly IReplayClock _clock;
        private readonly IEventTrackReader _reader;
        private readonly IReplayEventHandler _handler;

        private bool _isPlaying;

        /// <summary>
        /// 保存时钟、读取器与处理器，三者都不能为空；初始为播放状态。
        /// </summary>
        public BasicReplayController(IReplayClock clock, IEventTrackReader reader, IReplayEventHandler handler)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
            _isPlaying = true;
        }

        /// <summary>
        /// 指示是否接受时间推进，不表示轨道是否还有后续事件。
        /// </summary>
        public bool IsPlaying => _isPlaying;

        /// <summary>
        /// 恢复时间推进，不重置时钟。
        /// </summary>
        public void Play() => _isPlaying = true;

        /// <summary>
        /// 暂停时间推进，不重置时钟。
        /// </summary>
        public void Pause() => _isPlaying = false;

        /// <summary>
        /// 将时钟重置到零帧，不重放或撤销已派发事件。
        /// </summary>
        public void SeekToStart()
        {
            _clock.Reset(new FrameIndex(0));
        }

        /// <summary>
        /// 将时钟重置到指定帧，不重建历史状态。
        /// </summary>
        public void SeekToFrame(FrameIndex frame)
        {
            _clock.Reset(frame);
        }

        /// <summary>
        /// 播放时消耗以秒计的增量，按时钟给出的帧及读取顺序同步派发事件；异常向外传播。
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (!_isPlaying) return;

            while (_clock.TryConsume(deltaTime, out var nextFrame))
            {
                if (_reader.TryGetEvents(nextFrame, out var evts) && evts != null)
                {
                    for (int i = 0; i < evts.Count; i++)
                    {
                        var e = evts[i];
                        _handler.Handle(in e);
                    }
                }

                deltaTime = 0f;
            }
        }
    }
}

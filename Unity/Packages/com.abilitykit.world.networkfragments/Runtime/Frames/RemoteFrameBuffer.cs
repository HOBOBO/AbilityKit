using System;
using System.Collections.Generic;
using AbilityKit.Core.Collections;
using AbilityKit.Network.Abstractions;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 以非负整数帧号缓存远端帧，提供最高接收帧及其相对延迟位置。
    /// </summary>
    /// <remarks>
    /// 延迟只影响目标帧计算，不驱动模拟；调用方负责串行访问及主动裁剪历史。
    /// </remarks>
    public sealed class RemoteFrameBuffer<TFrame> : IRemoteFrameSource<TFrame>, IRemoteFrameSink<TFrame>
    {
        private readonly Dictionary<int, TFrame> _byFrame;
        private readonly SortedIntSet _frames;
        private int _maxReceivedFrame;

        /// <summary>
        /// 创建空缓存；初始容量不是上限，非正值按十六处理。
        /// </summary>
        public RemoteFrameBuffer(int initialCapacity = 256)
        {
            if (initialCapacity <= 0) initialCapacity = 16;
            _byFrame = new Dictionary<int, TFrame>(initialCapacity);
            _frames = new SortedIntSet(initialCapacity);
            _maxReceivedFrame = -1;
        }

        /// <summary>
        /// 获取或设置以帧为单位的目标延迟；此值未经校验，不影响缓存内容。
        /// </summary>
        public int DelayFrames { get; set; }

        /// <summary>
        /// 获取上次重置以来接收过的最高帧号；尚未收到帧时为负一，裁剪不会降低该值。
        /// </summary>
        public int MaxReceivedFrame => _maxReceivedFrame;

        /// <summary>
        /// 获取最高接收帧减去延迟帧数的位置；结果可能为负或不在缓存中。
        /// </summary>
        public int TargetFrame => _maxReceivedFrame - DelayFrames;

        /// <summary>
        /// 查找指定帧；没有缓存时返回假并输出默认值，不会移除帧。
        /// </summary>
        public bool TryGet(int frame, out TFrame frameData)
        {
            return _byFrame.TryGetValue(frame, out frameData);
        }

        /// <summary>
        /// 移除帧号严格小于保留边界的帧，不修改最高接收帧。
        /// </summary>
        public void TrimBefore(int minFrameInclusive)
        {
            if (_byFrame.Count == 0) return;

            var removeCount = _frames.LowerBound(minFrameInclusive);
            for (var index = 0; index < removeCount; index++)
            {
                _byFrame.Remove(_frames[index]);
            }

            if (removeCount > 0) _frames.RemoveRange(0, removeCount);
        }

        /// <summary>
        /// 按帧号保存数据；忽略负帧号，同帧后写覆盖先写，允许乱序追加。
        /// </summary>
        public void Add(int frame, TFrame frameData)
        {
            if (frame < 0) return;
            _byFrame[frame] = frameData;
            _frames.Add(frame);
            if (frame > _maxReceivedFrame) _maxReceivedFrame = frame;
        }

        /// <summary>
        /// 清空缓存并重置最高接收帧，不释放帧载荷、不修改延迟设置；可重复调用。
        /// </summary>
        public void Dispose()
        {
            _byFrame.Clear();
            _frames.Clear();
            _maxReceivedFrame = -1;
        }
    }
}

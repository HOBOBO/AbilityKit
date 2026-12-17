using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 按帧号模容量保存重演输入；新写入可覆盖同槽的旧帧。
    /// 保留数组引用而不深拷贝，写入方须保证历史内容在保留期内不被改写。
    /// </summary>
    public sealed class InputHistoryRingBuffer
    {
        private readonly int _capacity;
        private readonly FrameIndex[] _frames;
        private readonly PlayerInputCommand[][] _inputs;
        private readonly bool[] _has;

        /// <summary>
        /// 创建固定槽数的输入历史；容量必须大于零。
        /// </summary>
        public InputHistoryRingBuffer(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _frames = new FrameIndex[_capacity];
            _inputs = new PlayerInputCommand[_capacity][];
            _has = new bool[_capacity];
        }

        /// <summary>
        /// 获取可保留的历史槽数，不是当前条目数量。
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// 写入或覆盖对应槽位，空引用视为显式空输入帧。
        /// </summary>
        public void Store(FrameIndex frame, PlayerInputCommand[] inputs)
        {
            inputs ??= Array.Empty<PlayerInputCommand>();
            var idx = Mod(frame.Value, _capacity);
            _frames[idx] = frame;
            _inputs[idx] = inputs;
            _has[idx] = true;
        }

        /// <summary>
        /// 仅在槽位记录的帧号吻合时返回真并交回原数组；未命中时输出空数组。
        /// </summary>
        public bool TryGet(FrameIndex frame, out PlayerInputCommand[] inputs)
        {
            var idx = Mod(frame.Value, _capacity);
            if (_has[idx] && _frames[idx].Value == frame.Value)
            {
                inputs = _inputs[idx] ?? Array.Empty<PlayerInputCommand>();
                return true;
            }

            inputs = Array.Empty<PlayerInputCommand>();
            return false;
        }

        /// <summary>
        /// 使所有历史帧失效并清除缓冲区持有的输入引用，不修改已借出的数组。
        /// </summary>
        public void Clear()
        {
            Array.Clear(_has, 0, _has.Length);
            Array.Clear(_inputs, 0, _inputs.Length);
        }

        private static int Mod(int x, int m)
        {
            var r = x % m;
            return r < 0 ? r + m : r;
        }
    }
}

using System;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 按帧号模容量保存状态摘要；同槽的新记录会覆盖旧帧。
    /// </summary>
    public sealed class WorldStateHashRingBuffer
    {
        private readonly int _capacity;
        private readonly FrameIndex[] _frames;
        private readonly WorldStateHash[] _hashes;
        private readonly bool[] _has;

        /// <summary>
        /// 创建指定槽数的摘要历史；容量必须大于零。
        /// </summary>
        public WorldStateHashRingBuffer(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _frames = new FrameIndex[_capacity];
            _hashes = new WorldStateHash[_capacity];
            _has = new bool[_capacity];
        }

        /// <summary>
        /// 获取可存储的固定槽数，不是已存的摘要数量。
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// 保存指定帧的摘要，覆盖使用同一槽位的记录。
        /// </summary>
        public void Store(FrameIndex frame, WorldStateHash hash)
        {
            var idx = Mod(frame.Value, _capacity);
            _frames[idx] = frame;
            _hashes[idx] = hash;
            _has[idx] = true;
        }

        /// <summary>
        /// 读取该帧仍在槽位中的摘要；没有记录或已被覆盖时返回假。
        /// </summary>
        public bool TryGet(FrameIndex frame, out WorldStateHash hash)
        {
            var idx = Mod(frame.Value, _capacity);
            if (_has[idx] && _frames[idx].Value == frame.Value)
            {
                hash = _hashes[idx];
                return true;
            }

            hash = default;
            return false;
        }

        /// <summary>
        /// 使所有已记录摘要失效，保留已分配的存储供复用。
        /// </summary>
        public void Clear()
        {
            Array.Clear(_has, 0, _has.Length);
        }

        /// <summary>
        /// 使恢复点之后的旧分支哈希失效，等待重演重算。
        /// </summary>
        public void DiscardAfter(FrameIndex frame)
        {
            for (var index = 0; index < _capacity; index++)
            {
                if (_has[index] && _frames[index].Value > frame.Value) _has[index] = false;
            }
        }

        private static int Mod(int x, int m)
        {
            var r = x % m;
            return r < 0 ? r + m : r;
        }
    }
}

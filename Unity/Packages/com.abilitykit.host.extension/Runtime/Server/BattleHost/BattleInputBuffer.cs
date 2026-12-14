using System.Collections.Generic;
using AbilityKit.Core.Buffers;

namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 携带指定帧取出的输入批次，不包含任何已执行或已确认信息。
    /// </summary>
    public readonly struct BattleInputDrainResult<TInput>
    {
        /// <summary>
        /// 该批次对应的缓冲帧号。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 被取出的输入列表；缓冲实现不再持有该帧列表。
        /// </summary>
        public readonly IReadOnlyList<TInput> Inputs;

        /// <summary>
        /// 记录帧号与原列表引用，不复制输入。
        /// </summary>
        public BattleInputDrainResult(int frame, IReadOnlyList<TInput> inputs)
        {
            Frame = frame;
            Inputs = inputs;
        }

        /// <summary>
        /// 批次内的输入数；空引用按零计算。
        /// </summary>
        public int Count => Inputs?.Count ?? 0;
    }

    /// <summary>
    /// 按宿主帧接收和取出待提交输入，不推进世界。
    /// </summary>
    public interface IBattleInputBuffer<TInput>
    {
        /// <summary>
        /// 当前缓冲中有输入的不同帧数。
        /// </summary>
        int PendingFrameCount { get; }

        /// <summary>
        /// 尝试把一条输入加入指定帧，返回是否接收。
        /// </summary>
        bool Enqueue(int frame, TInput input);

        /// <summary>
        /// 全量复制后原子追加同帧输入，拒绝时不创建帧或写入部分命令。
        /// </summary>
        bool EnqueueBatch(int frame, IReadOnlyList<TInput> inputs);

        /// <summary>
        /// 取出并移除指定帧的批次；缺少该帧时返回空批次。
        /// </summary>
        BattleInputDrainResult<TInput> Drain(int frame);

        /// <summary>
        /// 丢弃指定帧的待提交输入。
        /// </summary>
        void ClearFrame(int frame);

        /// <summary>
        /// 丢弃严格早于指定帧的待提交输入。
        /// </summary>
        void ClearBefore(int frame);

        /// <summary>
        /// 丢弃所有帧的待提交输入。
        /// </summary>
        void Clear();
    }

    /// <summary>
    /// 按帧独立保存输入，同帧保持追加顺序；容量限制帧数而非命令数，调用方须串行访问。
    /// </summary>
    public sealed class BattleInputBuffer<TInput> : IBattleInputBuffer<TInput>, IBufferCapacityControl
    {
        private readonly Dictionary<int, List<TInput>> _inputsByFrame = new Dictionary<int, List<TInput>>();
        private readonly int _initialFrameCapacity;
        private int _maxPendingFrames;

        /// <summary>
        /// 创建空缓冲；每帧初始容量非正时用八，最大帧数为零时不设显式上限，负数抛出异常。
        /// </summary>
        public BattleInputBuffer(int initialFrameCapacity = 8, int maxPendingFrames = 0)
        {
            if (maxPendingFrames < 0)
            {
                throw new System.ArgumentOutOfRangeException(nameof(maxPendingFrames));
            }

            _initialFrameCapacity = initialFrameCapacity > 0 ? initialFrameCapacity : 8;
            _maxPendingFrames = maxPendingFrames == 0 ? int.MaxValue : maxPendingFrames;
        }

        /// <summary>
        /// 当前缓冲中不同帧的数量。
        /// </summary>
        public int PendingFrameCount => _inputsByFrame.Count;

        /// <summary>
        /// 当前最多允许缓冲的不同帧数；最大整数表示无限制。
        /// </summary>
        public int Capacity => _maxPendingFrames;

        /// <summary>
        /// 是否设置了小于最大整数的显式帧数限制。
        /// </summary>
        public bool IsCapacityBounded => _maxPendingFrames != int.MaxValue;

        /// <summary>
        /// 追加到同帧末尾；负帧或新增帧会超容量时返回假，已有帧不受帧数上限限制。
        /// </summary>
        public bool Enqueue(int frame, TInput input)
        {
            if (frame < 0)
            {
                return false;
            }

            if (!_inputsByFrame.TryGetValue(frame, out var list))
            {
                if (_inputsByFrame.Count >= _maxPendingFrames)
                {
                    return false;
                }

                list = new List<TInput>(_initialFrameCapacity);
                _inputsByFrame[frame] = list;
            }

            list.Add(input);
            return true;
        }

        /// <summary>
        /// 在容量检查及输入复制成功后一次追加，保持原数组次序。
        /// </summary>
        public bool EnqueueBatch(int frame, IReadOnlyList<TInput> inputs)
        {
            if (frame < 0 || inputs == null || inputs.Count == 0 ||
                !_inputsByFrame.ContainsKey(frame) && _inputsByFrame.Count >= _maxPendingFrames) return false;
            var copy = new TInput[inputs.Count];
            for (var index = 0; index < copy.Length; index++) copy[index] = inputs[index];
            if (_inputsByFrame.TryGetValue(frame, out var previous))
            {
                var combined = new List<TInput>(previous.Count + copy.Length);
                combined.AddRange(previous);
                combined.AddRange(copy);
                _inputsByFrame[frame] = combined;
            }
            else _inputsByFrame.Add(frame, new List<TInput>(copy));
            return true;
        }

        /// <summary>
        /// 移除该帧并交出原列表，不复制或重排输入；未命中时返回空列表。
        /// </summary>
        public BattleInputDrainResult<TInput> Drain(int frame)
        {
            if (!_inputsByFrame.TryGetValue(frame, out var list) || list == null || list.Count == 0)
            {
                _inputsByFrame.Remove(frame);
                return new BattleInputDrainResult<TInput>(frame, System.Array.Empty<TInput>());
            }

            _inputsByFrame.Remove(frame);
            return new BattleInputDrainResult<TInput>(frame, list);
        }

        /// <summary>
        /// 删除该帧的全部输入，不影响其他帧。
        /// </summary>
        public void ClearFrame(int frame)
        {
            _inputsByFrame.Remove(frame);
        }

        /// <summary>
        /// 扫描当前缓冲并删除帧号小于给定值的条目，保留边界帧。
        /// </summary>
        public void ClearBefore(int frame)
        {
            if (_inputsByFrame.Count == 0)
            {
                return;
            }

            var keysToRemove = new List<int>();
            foreach (var pair in _inputsByFrame)
            {
                if (pair.Key < frame)
                {
                    keysToRemove.Add(pair.Key);
                }
            }

            for (int i = 0; i < keysToRemove.Count; i++)
            {
                _inputsByFrame.Remove(keysToRemove[i]);
            }
        }

        /// <summary>
        /// 清空缓冲而不改变容量限制。
        /// </summary>
        public void Clear()
        {
            _inputsByFrame.Clear();
        }

        /// <summary>
        /// 尝试更新帧数上限；非正值或不足以容纳当前条目时保持不变，不逐出已有帧。
        /// </summary>
        public bool TrySetCapacity(int capacity)
        {
            if (capacity <= 0 || capacity < _inputsByFrame.Count)
            {
                return false;
            }

            _maxPendingFrames = capacity;
            return true;
        }

        /// <summary>
        /// 取消显式帧数上限，保留当前输入。
        /// </summary>
        public void RemoveCapacityLimit()
        {
            _maxPendingFrames = int.MaxValue;
        }
    }
}

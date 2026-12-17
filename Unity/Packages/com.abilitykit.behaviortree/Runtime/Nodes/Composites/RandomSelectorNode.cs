using System.Collections.Generic;
using System.Text;
using AbilityKit.Deterministic;

using AbilityKit.BehaviorTree.Blackboard;
using AbilityKit.BehaviorTree.Definition;
using AbilityKit.BehaviorTree.Execution;
using AbilityKit.BehaviorTree.Registry;
namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 使用节点专属确定性随机流洗牌子节点，再依次尝试；首次成功即完成，候选全部失败时失败。
    /// </summary>
    public class RandomSelectorNode : CompositeNode, NodeStateful
    {
        private DeterministicRandom _random = null!;
        private readonly List<int> _pool = new();
        private readonly List<int> _order = new();
        private int _childCount;

        /// <summary>
        /// 保存节点专属随机流及候选数量，供启动和中止后的洗牌使用。
        /// </summary>
        protected override void OnCompositeInit(in NodeInitContext context)
        {
            _random = context.Random;
            _childCount = context.ChildCount;
        }

        /// <summary>
        /// 新一轮开始时洗牌全部候选子节点，不沿用上一轮顺序。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            Shuffle();
        }

        /// <summary>
        /// 返回尚未完成的候选列表末项；列表为空时返回零，但不会派发。
        /// </summary>
        protected internal override int CurrentChildIndex
            => _order.Count > 0 ? _order[_order.Count - 1] : 0;

        /// <summary>
        /// 移除刚结束的候选并记录其结果；失败且还有候选时可继续。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            if (_order.Count > 0) _order.RemoveAt(_order.Count - 1);
            State = childState;
        }

        /// <summary>
        /// 仍有未尝试的候选且当前未成功时允许派发。
        /// </summary>
        protected internal override bool CanExecute()
            => _order.Count > 0 && State != NodeState.Success;

        /// <summary>
        /// 重新洗牌全部候选并标记为运行中，不按传入的分支索引定位。
        /// </summary>
        protected internal override void OnConditionalAbort(int childIndex)
        {
            Shuffle();
            State = NodeState.Running;
        }

        private void Shuffle()
        {
            _order.Clear();
            _pool.Clear();
            for (var i = 0; i < _childCount; i++) _pool.Add(i);
            for (var i = _childCount; i > 0; i--)
            {
                var j = _random.NextInt32(0, i);
                var index = _pool[j];
                _order.Add(index);
                _pool[j] = _pool[i - 1];
                _pool[i - 1] = index;
            }
        }

        /// <summary>
        /// 按内部列表顺序保存剩余候选的相对索引，恢复后仍从末项派发。
        /// </summary>
        public string CaptureState()
        {
            var builder = new StringBuilder();
            for (var i = 0; i < _order.Count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append(_order[i]);
            }
            return builder.ToString();
        }

        /// <summary>
        /// 清空现有列表，按载荷中的逗号分隔索引重建剩余候选；空载荷表示没有候选，不重新洗牌。
        /// </summary>
        public void RestoreState(string payload)
        {
            _order.Clear();
            if (string.IsNullOrEmpty(payload)) return;
            foreach (var part in payload.Split(','))
            {
                _order.Add(int.Parse(part));
            }
        }
    }
}

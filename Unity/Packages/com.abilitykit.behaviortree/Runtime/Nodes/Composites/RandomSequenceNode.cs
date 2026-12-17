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
    /// 使用节点专属确定性随机流洗牌子节点，再依次执行；遇到失败即停止，全部成功才成功。
    /// </summary>
    public class RandomSequenceNode : CompositeNode, NodeStateful
    {
        private DeterministicRandom _random = null!;
        private readonly List<int> _pool = new();
        private readonly List<int> _order = new();
        private int _childCount;

        /// <summary>
        /// 保存节点专属随机流及子节点数量，供启动和中止后的洗牌使用。
        /// </summary>
        protected override void OnCompositeInit(in NodeInitContext context)
        {
            _random = context.Random;
            _childCount = context.ChildCount;
        }

        /// <summary>
        /// 新一轮开始时重新洗牌全部子节点。
        /// </summary>
        public override void OnStart(AbilityKit.BehaviorTree.Execution.ExecutionContext context)
        {
            Shuffle();
        }

        /// <summary>
        /// 返回未完成列表的末项；列表为空时返回零，但不会派发。
        /// </summary>
        protected internal override int CurrentChildIndex
            => _order.Count > 0 ? _order[_order.Count - 1] : 0;

        /// <summary>
        /// 移除刚结束的子节点。成功时按剩余数量返回运行中或成功，非成功结果直接保留。
        /// </summary>
        protected internal override void OnChildExecuted(int childIndex, NodeState childState)
        {
            if (_order.Count > 0) _order.RemoveAt(_order.Count - 1);
            State = childState == NodeState.Success
                ? (_order.Count == 0 ? NodeState.Success : NodeState.Running)
                : childState;
        }

        /// <summary>
        /// 还有待执行的子节点且当前未失败时允许派发。
        /// </summary>
        protected internal override bool CanExecute()
            => _order.Count > 0 && State != NodeState.Failure;

        /// <summary>
        /// 重新洗牌全部子节点并标记为运行中，不按传入的分支索引定位。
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
        /// 按内部列表顺序保存剩余子节点的相对索引，恢复后仍从末项派发。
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
        /// 清空现有列表，按载荷中的逗号分隔索引重建剩余子节点；空载荷视为耗尽，不重新洗牌。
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

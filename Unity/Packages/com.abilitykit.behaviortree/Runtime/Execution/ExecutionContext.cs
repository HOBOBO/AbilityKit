using System;
using AbilityKit.Deterministic;
using Blackboard = AbilityKit.BehaviorTree.Blackboard.Blackboard;

namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 随树实例复用的节点执行上下文，提供黑板、宿主服务和推进时钟。
    /// 帧号、时间和停止原因会随回调更新；缓存上下文引用不会固定这些值。
    /// </summary>
    public sealed class ExecutionContext
    {
        /// <summary>
        /// 当前树实例使用的可变黑板。
        /// </summary>
        public AbilityKit.BehaviorTree.Blackboard.Blackboard Blackboard { get; }
        /// <summary>
        /// 节点按类型请求宿主服务的解析器。
        /// </summary>
        public ServiceResolver Services { get; }
        /// <summary>
        /// 最近一次启用或推进时宿主传入的帧号。
        /// </summary>
        public int Frame { get; internal set; }
        /// <summary>
        /// 最近一次启用或推进时宿主传入的定点时间。
        /// </summary>
        public Fixed64 Time { get; internal set; }
        /// <summary>
        /// 当前停止回调的触发原因；回调结束后恢复为 <see cref="NodeStopReason.None"/>。
        /// </summary>
        public NodeStopReason StopReason { get; private set; }

        /// <summary>
        /// 使用指定黑板和服务解析器创建上下文，也可用于直接驱动节点的测试。
        /// 黑板不能为空；未提供解析器时使用没有预注册服务的默认解析器。
        /// </summary>
        public ExecutionContext(AbilityKit.BehaviorTree.Blackboard.Blackboard blackboard, ServiceResolver services)
        {
            Blackboard = blackboard ?? throw new ArgumentNullException(nameof(blackboard));
            Services = services ?? new DefaultServiceResolver();
        }

        internal void BeginTick(int frame, Fixed64 time)
        {
            Frame = frame;
            Time = time;
        }

        internal void BeginStop(NodeStopReason reason)
        {
            StopReason = reason;
        }

        internal void EndStop()
        {
            StopReason = NodeStopReason.None;
        }
    }
}

using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 从上下文读取指定类型的资源，在本节点退出或中断时移除槽位并调用可选释放动作。
    /// </summary>
    public sealed class DisposeResourceNode<T> : IFlowNode
    {
        private readonly Action<T> _dispose;

        /// <summary>
        /// 保存可选释放委托；委托为空时仍会尝试移除槽位。
        /// </summary>
        public DisposeResourceNode(Action<T> dispose)
        {
            _dispose = dispose;
        }

        /// <summary>
        /// 进入时不读取或释放资源。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
        }

        /// <summary>
        /// 报告成功，释放动作由退出钩子执行。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            return FlowStatus.Succeeded;
        }

        /// <summary>
        /// 查找当前可见资源，先从当前写入层移除同类型槽位，再调用释放动作；查不到时无操作。
        /// 资源应位于当前层；读取可能命中外层，但移除不会向外层查找。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            if (!ctx.TryGet(out T value)) return;
            ctx.Remove<T>();
            _dispose?.Invoke(value);
        }

        /// <summary>
        /// 采用与正常退出相同的移除和释放步骤。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            Exit(ctx);
        }
    }
}

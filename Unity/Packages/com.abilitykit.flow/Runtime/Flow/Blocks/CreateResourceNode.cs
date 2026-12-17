using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 进入时创建资源并写入当前类型槽位；资源使用和清理由后续节点负责。
    /// </summary>
    public sealed class CreateResourceNode<T> : IFlowNode
    {
        private readonly Func<FlowContext, T> _create;
        private bool _created;

        /// <summary>
        /// 保存非空创建委托；构造时不创建资源。
        /// </summary>
        public CreateResourceNode(Func<FlowContext, T> create)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
        }

        /// <summary>
        /// 每次进入都调用创建委托并写入当前作用域，替换同类型槽位原有值。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            /*
             * 资源只在进入时创建；复用节点开始新一轮运行时必须重新写入当前槽位。
             */
            var value = _create(ctx);
            ctx.Set(value);
            _created = true;
        }

        /// <summary>
        /// 直接报告成功；推进不会重新创建资源。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            return FlowStatus.Succeeded;
        }

        /// <summary>
        /// 正常退出节点不清理资源，供同一作用域内的后续节点读取。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
        }

        /// <summary>
        /// 本节点的中断钩子不移除槽位或释放资源。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
        }
    }
}

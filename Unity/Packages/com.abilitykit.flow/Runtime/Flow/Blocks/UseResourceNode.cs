using System;

namespace AbilityKit.Ability.Flow.Blocks
{
    /// <summary>
    /// 持有本节点创建的资源，并在正常退出或中断时移除槽位并尝试释放它。
    /// </summary>
    public sealed class UseResourceNode<T> : IFlowNode
    {
        private readonly Func<FlowContext, T> _create;
        private readonly Action<T> _dispose;
        private T _value;
        private bool _created;

        /// <summary>
        /// 保存非空创建委托和可选释放委托；构造时不获取资源。
        /// </summary>
        public UseResourceNode(Func<FlowContext, T> create, Action<T> dispose)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
            _dispose = dispose;
        }

        /// <summary>
        /// 创建资源并保留其引用，同时写入当前作用域的同类型槽位。
        /// </summary>
        public void Enter(FlowContext ctx)
        {
            _value = _create(ctx);
            _created = true;
            ctx.Set(_value);
        }

        /// <summary>
        /// 直接报告成功，由退出阶段负责清理已创建的资源。
        /// </summary>
        public FlowStatus Tick(FlowContext ctx, float deltaTime)
        {
            return FlowStatus.Succeeded;
        }

        /// <summary>
        /// 若已创建资源，先移除槽位，再对本节点保存的资源调用释放动作。
        /// 释放动作异常向外传播，内部持有状态仅在清理正常返回后重置。
        /// </summary>
        public void Exit(FlowContext ctx)
        {
            if (_created)
            {
                ctx.Remove<T>();
                _dispose?.Invoke(_value);
            }

            _value = default;
            _created = false;
        }

        /// <summary>
        /// 采用与正常退出相同的清理路径。
        /// </summary>
        public void Interrupt(FlowContext ctx)
        {
            Exit(ctx);
        }
    }
}

using System;
using System.Collections.Generic;

namespace AbilityKit.Context
{
    /// <summary>
    /// 描述流程登记后的阶段；阶段本身不决定实体释放。
    /// </summary>
    public enum FlowContextPhase
    {
        /// <summary>
        /// 流程已登记，尚未标记为运行。
        /// </summary>
        Created = 0,
        /// <summary>
        /// 流程处于运行阶段。
        /// </summary>
        Running = 1,
        /// <summary>
        /// 流程已正常完成。
        /// </summary>
        Completed = 2,
        /// <summary>
        /// 流程已取消。
        /// </summary>
        Cancelled = 3,
        /// <summary>
        /// 流程以失败结束。
        /// </summary>
        Failed = 4
    }

    /// <summary>
    /// 流程元数据的只读副本，不包含实体与子流程列表。
    /// </summary>
    public readonly struct FlowContextInfo
    {
        /// <summary>
        /// 当前注册表分配的流程编号。
        /// </summary>
        public readonly long FlowId;
        /// <summary>
        /// 父流程编号；零表示没有父流程。
        /// </summary>
        public readonly long ParentFlowId;
        /// <summary>
        /// 调用方提供的所有者实体编号；零表示未指定。
        /// </summary>
        public readonly long OwnerEntityId;
        /// <summary>
        /// 流程显示名称。
        /// </summary>
        public readonly string Name;
        /// <summary>
        /// 读取元数据时的流程阶段。
        /// </summary>
        public readonly FlowContextPhase Phase;
        /// <summary>
        /// 以 Unix 毫秒表示创建时间。
        /// </summary>
        public readonly long CreatedAtMs;
        /// <summary>
        /// 以 Unix 毫秒表示最近一次流程记录更新的时间。
        /// </summary>
        public readonly long UpdatedAtMs;

        /// <summary>
        /// 原样保存调用方提供的元数据，不重新读取流程或校验编号。
        /// </summary>
        public FlowContextInfo(
            long flowId,
            long parentFlowId,
            long ownerEntityId,
            string name,
            FlowContextPhase phase,
            long createdAtMs,
            long updatedAtMs)
        {
            FlowId = flowId;
            ParentFlowId = parentFlowId;
            OwnerEntityId = ownerEntityId;
            Name = name;
            Phase = phase;
            CreatedAtMs = createdAtMs;
            UpdatedAtMs = updatedAtMs;
        }

        /// <summary>
        /// 仅已创建和运行阶段视为活跃。
        /// </summary>
        public bool IsActive => Phase == FlowContextPhase.Created || Phase == FlowContextPhase.Running;
        /// <summary>
        /// 完成、取消或失败阶段均视为终态。
        /// </summary>
        public bool IsTerminal => Phase == FlowContextPhase.Completed || Phase == FlowContextPhase.Cancelled || Phase == FlowContextPhase.Failed;
    }

    /// <summary>
    /// 记录注册表内流程的阶段、实体和子流程关联，不拥有实体的销毁时机。
    /// </summary>
    public sealed class FlowContext
    {
        private readonly List<long> _entityIds = new List<long>();
        private readonly List<long> _childFlowIds = new List<long>();

        internal FlowContext(long flowId, long parentFlowId, long ownerEntityId, string name)
        {
            FlowId = flowId;
            ParentFlowId = parentFlowId;
            OwnerEntityId = ownerEntityId;
            Name = name;
            Phase = FlowContextPhase.Created;
            CreatedAtMs = TimeUtil.CurrentTimeMs;
            UpdatedAtMs = CreatedAtMs;
        }

        /// <summary>
        /// 返回注册表分配的流程编号。
        /// </summary>
        public long FlowId { get; }
        /// <summary>
        /// 返回父流程编号；零表示根流程。
        /// </summary>
        public long ParentFlowId { get; }
        /// <summary>
        /// 返回创建时记录的所有者编号，不保证该实体仍存在。
        /// </summary>
        public long OwnerEntityId { get; }
        /// <summary>
        /// 返回创建时设置的显示名。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 返回当前登记的阶段。
        /// </summary>
        public FlowContextPhase Phase { get; private set; }
        /// <summary>
        /// 返回流程创建的 Unix 毫秒时间，不是模拟时钟。
        /// </summary>
        public long CreatedAtMs { get; }
        /// <summary>
        /// 返回阶段或成员关系最近一次更新的 Unix 毫秒时间。
        /// </summary>
        public long UpdatedAtMs { get; private set; }
        /// <summary>
        /// 返回实体编号列表的实时只读视图，不复制成员。
        /// </summary>
        public IReadOnlyList<long> EntityIds => _entityIds;
        /// <summary>
        /// 返回子流程编号列表的实时只读视图，不复制成员。
        /// </summary>
        public IReadOnlyList<long> ChildFlowIds => _childFlowIds;

        /// <summary>
        /// 复制流程元数据，不复制成员列表。
        /// </summary>
        public FlowContextInfo ToInfo()
        {
            return new FlowContextInfo(FlowId, ParentFlowId, OwnerEntityId, Name, Phase, CreatedAtMs, UpdatedAtMs);
        }

        internal void SetPhase(FlowContextPhase phase)
        {
            Phase = phase;
            UpdatedAtMs = TimeUtil.CurrentTimeMs;
        }

        internal void AddEntity(long entityId)
        {
            if (!_entityIds.Contains(entityId))
                _entityIds.Add(entityId);
            UpdatedAtMs = TimeUtil.CurrentTimeMs;
        }

        internal bool RemoveEntity(long entityId)
        {
            var removed = _entityIds.Remove(entityId);
            if (removed)
                UpdatedAtMs = TimeUtil.CurrentTimeMs;
            return removed;
        }

        internal void AddChildFlow(long flowId)
        {
            if (!_childFlowIds.Contains(flowId))
                _childFlowIds.Add(flowId);
            UpdatedAtMs = TimeUtil.CurrentTimeMs;
        }

    }

    /// <summary>
    /// 持有流程编号并在完成、取消、失败或释放时设置阶段；不销毁流程或其实体。
    /// </summary>
    public sealed class FlowContextScope : IDisposable
    {
        private readonly ContextRegistry _registry;
        private readonly FlowContextPhase _disposePhase;
        private bool _disposed;

        internal FlowContextScope(ContextRegistry registry, long flowId, FlowContextPhase disposePhase)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            FlowId = flowId;
            _disposePhase = disposePhase;
        }

        /// <summary>
        /// 返回此作用域绑定的流程编号。
        /// </summary>
        public long FlowId { get; }

        /// <summary>
        /// 立即在流程下创建实体并返回编号。
        /// </summary>
        public long CreateEntity()
        {
            return _registry.CreateInFlow(FlowId).Build();
        }

        /// <summary>
        /// 立即在流程下创建实体，并返回可追加属性的构建器。
        /// </summary>
        public EntityBuilder Create()
        {
            return _registry.CreateInFlow(FlowId);
        }

        /// <summary>
        /// 首次结束作用域时将流程标记为完成；之后调用不再修改阶段。
        /// </summary>
        public void Complete()
        {
            if (_disposed)
                return;

            _registry.SetFlowPhase(FlowId, FlowContextPhase.Completed);
            _disposed = true;
        }

        /// <summary>
        /// 首次结束作用域时将流程标记为取消；之后调用不再修改阶段。
        /// </summary>
        public void Cancel()
        {
            if (_disposed)
                return;

            _registry.SetFlowPhase(FlowId, FlowContextPhase.Cancelled);
            _disposed = true;
        }

        /// <summary>
        /// 首次结束作用域时将流程标记为失败；之后调用不再修改阶段。
        /// </summary>
        public void Fail()
        {
            if (_disposed)
                return;

            _registry.SetFlowPhase(FlowId, FlowContextPhase.Failed);
            _disposed = true;
        }

        /// <summary>
        /// 尚未显式结束时设置约定的释放阶段；重复释放不再更新流程。
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            _registry.SetFlowPhase(FlowId, _disposePhase);
            _disposed = true;
        }
    }
}

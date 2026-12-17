using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 表示旧版状态机快照树的一个节点；结构和动作载荷由节点种类区分。
    /// </summary>
    public sealed class StateMachineTreeSnapshot
    {
        /// <summary>
        /// 保存节点字段和子项列表引用；空标识归一为空字符串，空子项列表视为空集合。
        /// </summary>
        public StateMachineTreeSnapshot(
            SnapshotNodeKind kind,
            string stateId,
            bool isActive,
            string activeStateId,
            string rememberedStartStateId,
            CompositeActionStateSnapshot actionState,
            IReadOnlyList<StateMachineTreeSnapshot> children)
        {
            Kind = kind;
            StateId = stateId ?? string.Empty;
            IsActive = isActive;
            ActiveStateId = activeStateId ?? string.Empty;
            RememberedStartStateId = rememberedStartStateId ?? string.Empty;
            ActionState = actionState;
            Children = children ?? Array.Empty<StateMachineTreeSnapshot>();
        }

        /// <summary>
        /// 区分机器结构节点与复合动作状态叶子。
        /// </summary>
        public SnapshotNodeKind Kind { get; }
        /// <summary>
        /// 节点在父机器中的状态标识；根节点使用空字符串。
        /// </summary>
        public string StateId { get; }
        /// <summary>
        /// 捕获时节点是否活动；叶子的该标记不用于重新选择父机器的活动状态。
        /// </summary>
        public bool IsActive { get; }
        /// <summary>
        /// 机器捕获时的活动子状态标识；非活动机器和动作状态叶子不填该值。
        /// </summary>
        public string ActiveStateId { get; }
        /// <summary>
        /// 机器捕获时保存的启动状态标识，恢复时用于设置再次进入的起点。
        /// </summary>
        public string RememberedStartStateId { get; }
        /// <summary>
        /// 复合动作状态叶子的运行进度；机器节点不携带此载荷。
        /// </summary>
        public CompositeActionStateSnapshot ActionState { get; }
        /// <summary>
        /// 捕获的直接子节点列表；恢复时按状态标识关联当前子状态。
        /// </summary>
        public IReadOnlyList<StateMachineTreeSnapshot> Children { get; }
    }
}

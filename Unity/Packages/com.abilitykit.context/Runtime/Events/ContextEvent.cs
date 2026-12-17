namespace AbilityKit.Context
{
    /// <summary>
    /// 上下文事件数据
    /// </summary>
    public readonly struct ContextEvent
    {
        /// <summary>
        /// 指定通知的是实体、属性还是流程变更。
        /// </summary>
        public ContextEventType Type { get; }
        /// <summary>
        /// 关联实体编号；纯流程通知使用零。
        /// </summary>
        public long EntityId { get; }
        /// <summary>
        /// 关联流程编号；未关联时为零。
        /// </summary>
        public long FlowId { get; }
        /// <summary>
        /// 流程通知携带的父流程编号；零表示未指定。
        /// </summary>
        public long ParentFlowId { get; }
        /// <summary>
        /// 流程通知携带的所有者实体编号；零表示未指定。
        /// </summary>
        public long OwnerEntityId { get; }
        /// <summary>
        /// 流程通知时记录的阶段；非流程通知不应使用此字段判断流程状态。
        /// </summary>
        public FlowContextPhase FlowPhase { get; }
        /// <summary>
        /// 属性变更对应的类型编号；非属性通知默认为零。
        /// </summary>
        public int PropertyTypeId { get; }
        /// <summary>
        /// 属性变更键；未指定时为空引用。
        /// </summary>
        public string ChangedKey { get; }
        /// <summary>
        /// 变更前载荷；依事件来源可为空引用，不是深拷贝。
        /// </summary>
        public object OldValue { get; }
        /// <summary>
        /// 变更后载荷；依事件来源可为空引用，不是深拷贝。
        /// </summary>
        public object NewValue { get; }

        /// <summary>
        /// 按给定字段封装通知；不验证实体或流程是否存在，不复制载荷对象。
        /// </summary>
        public ContextEvent(
            ContextEventType type,
            long entityId,
            long flowId = 0,
            long parentFlowId = 0,
            long ownerEntityId = 0,
            FlowContextPhase flowPhase = FlowContextPhase.Created,
            int propertyTypeId = 0,
            string changedKey = null,
            object oldValue = null,
            object newValue = null)
        {
            Type = type;
            EntityId = entityId;
            FlowId = flowId;
            ParentFlowId = parentFlowId;
            OwnerEntityId = ownerEntityId;
            FlowPhase = flowPhase;
            PropertyTypeId = propertyTypeId;
            ChangedKey = changedKey;
            OldValue = oldValue;
            NewValue = newValue;
        }

        /// <summary>
        /// 创建实体登记完成的通知，可附带流程编号。
        /// </summary>
        public static ContextEvent Created(long entityId, long flowId = 0)
        {
            return new ContextEvent(ContextEventType.Created, entityId, flowId);
        }

        /// <summary>
        /// 创建带实体、流程和属性类型的更新通知，原样保留新旧载荷。
        /// </summary>
        public static ContextEvent Updated(
            long entityId,
            long flowId,
            int propertyTypeId,
            string key,
            object oldValue,
            object newValue)
        {
            return new ContextEvent(ContextEventType.Updated, entityId, flowId, propertyTypeId: propertyTypeId, changedKey: key, oldValue: oldValue, newValue: newValue);
        }

        /// <summary>
        /// 创建不关联流程的属性更新通知。
        /// </summary>
        public static ContextEvent Updated(long entityId, int propertyTypeId, string key, object oldValue, object newValue)
        {
            return Updated(entityId, 0, propertyTypeId, key, oldValue, newValue);
        }

        /// <summary>
        /// 构造删除提交前使用的实体通知。
        /// </summary>
        public static ContextEvent Destroying(long entityId, long flowId = 0)
        {
            return new ContextEvent(ContextEventType.Destroying, entityId, flowId);
        }

        /// <summary>
        /// 构造删除提交后使用的实体通知。
        /// </summary>
        public static ContextEvent Destroyed(long entityId, long flowId = 0)
        {
            return new ContextEvent(ContextEventType.Destroyed, entityId, flowId);
        }

        /// <summary>
        /// 构造流程创建通知，以零作为实体编号。
        /// </summary>
        public static ContextEvent FlowCreated(long flowId, long ownerEntityId, long parentFlowId, FlowContextPhase phase)
        {
            return new ContextEvent(ContextEventType.FlowCreated, 0, flowId, parentFlowId, ownerEntityId, phase);
        }

        /// <summary>
        /// 构造流程阶段变更通知，携带变更后的阶段。
        /// </summary>
        public static ContextEvent FlowPhaseChanged(long flowId, long ownerEntityId, long parentFlowId, FlowContextPhase phase)
        {
            return new ContextEvent(ContextEventType.FlowPhaseChanged, 0, flowId, parentFlowId, ownerEntityId, phase);
        }
    }
}

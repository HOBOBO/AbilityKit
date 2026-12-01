namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 触发器执行记录
    /// </summary>
    public readonly struct TriggerTraceRecord
    {

        /// <summary>
        /// 用于诊断关联的触发器标识；普通运行器取注册顺序转换后的整数值。
        /// </summary>
        public readonly int TriggerId;

        /// <summary>
        /// 触发器注册的排序相位。
        /// </summary>
        public readonly int Phase;

        /// <summary>
        /// 触发器在相位内的排序优先级。
        /// </summary>
        public readonly int Priority;

        /// <summary>
        /// 用于同相位同优先级决胜的注册顺序。
        /// </summary>
        public readonly long Order;

        /// <summary>
        /// 产生这条记录的执行阶段或结果。
        /// </summary>
        public readonly TriggerRecordKind Kind;

        /// <summary>
        /// 可用的条件求值结果；无结果或不适用时为空。
        /// </summary>
        public readonly bool? PredicateResult;

        /// <summary>
        /// 可用的短路原因；不适用时为空。
        /// </summary>
        public readonly ShortCircuitReason? ShortCircuitReason;

        /// <summary>
        /// 记录产生时的时钟计数；普通运行器使用单调时钟刻度。
        /// </summary>
        public readonly long Timestamp;

        /// <summary>
        /// 被记录阶段的耗时刻度，不是战斗帧编号；普通运行器在无耗时数据的短路记录中填零。
        /// </summary>
        public readonly long ElapsedTicks;

        /// <summary>
        /// 供诊断显示的范围路径；普通运行器填空字符串。
        /// </summary>
        public readonly string ScopePath;

        /// <summary>
        /// 按给定字段构造一条追踪记录，不补全或校验诊断数据。
        /// </summary>
        public TriggerTraceRecord(
            int triggerId,
            int phase,
            int priority,
            long order,
            TriggerRecordKind kind,
            bool? predicateResult,
            ShortCircuitReason? shortCircuitReason,
            long timestamp,
            long elapsedTicks,
            string scopePath)
        {
            TriggerId = triggerId;
            Phase = phase;
            Priority = priority;
            Order = order;
            Kind = kind;
            PredicateResult = predicateResult;
            ShortCircuitReason = shortCircuitReason;
            Timestamp = timestamp;
            ElapsedTicks = elapsedTicks;
            ScopePath = scopePath;
        }
    }

    /// <summary>
    /// 触发器记录类型
    /// </summary>
    public enum TriggerRecordKind
    {

        /// <summary>
        /// 记录一次条件求值。
        /// </summary>
        Evaluated = 0,

        /// <summary>
        /// 记录一次触发器执行。
        /// </summary>
        Executed = 1,

        /// <summary>
        /// 记录一次触发器短路。
        /// </summary>
        ShortCircuited = 2,
    }
}

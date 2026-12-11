using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// TriggerPlan 行为树主线执行节点。
    /// 用于承载配置化 TriggerPlan 的 Sequence、Selector、If、Repeat、ActionCall 等正式执行结构。
    /// 与 Runtime/Executable 的旧 DSL/示例体系分离，后者仅作为兼容和迁移参考。
    /// </summary>
    public interface ITriggerPlanExecutable
    {
        /// <summary>
        /// 节点的可读名称，用于诊断，不作为持久化标识。
        /// </summary>
        string Name { get; }
        /// <summary>
        /// 节点类别，供识别执行结构和静态校验。
        /// </summary>
        ETriggerPlanExecutableKind Kind { get; }
        /// <summary>
        /// 被随机父节点选择时使用的相对权重。
        /// </summary>
        float Weight { get; }

        /// <summary>
        /// 执行节点并返回成功、跳过或失败；节点失败不撤销已经发生的副作用。
        /// </summary>
        TriggerPlanExecutionResult Execute<TCtx>(object args, in ExecCtx<TCtx> ctx)
            where TCtx : class;
    }
}

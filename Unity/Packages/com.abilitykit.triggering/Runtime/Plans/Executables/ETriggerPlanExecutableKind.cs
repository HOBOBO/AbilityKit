namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 用于识别执行树节点的结构类别；实际执行语义由节点实现决定。
    /// </summary>
    public enum ETriggerPlanExecutableKind : byte
    {
        /// <summary>
        /// 调用一个已配置的动作。
        /// </summary>
        Action = 0,
        /// <summary>
        /// 按顺序遍历子节点。
        /// </summary>
        Sequence = 1,
        /// <summary>
        /// 按顺序尝试分支直至遇到非跳过结果。
        /// </summary>
        Selector = 2,
        /// <summary>
        /// 按权重抽取单个分支。
        /// </summary>
        Random = 3,
        /// <summary>
        /// 按条件选择两个分支之一。
        /// </summary>
        If = 4,
        /// <summary>
        /// 在一次同步调用中遍历并列分支，不创建并行任务。
        /// </summary>
        Parallel = 5,
        /// <summary>
        /// 按次数上限循环。
        /// </summary>
        Repeat = 6,
        /// <summary>
        /// 按终止条件与轮数上限循环。
        /// </summary>
        Until = 7,
        /// <summary>
        /// 反转成功与失败，保留跳过。
        /// </summary>
        Invert = 8,
        /// <summary>
        /// 将子节点结果转成成功。
        /// </summary>
        Succeed = 9,
        /// <summary>
        /// 用节点指定的原因报告失败。
        /// </summary>
        Fail = 10,
        /// <summary>
        /// 直接执行或登记子节点，由调度模式决定。
        /// </summary>
        Scheduled = 11,
        /// <summary>
        /// 携带元数据并转发子节点执行。
        /// </summary>
        Metadata = 12,
        /// <summary>
        /// 逐项绑定集合元素并执行子节点。
        /// </summary>
        ForEach = 13,
    }
}

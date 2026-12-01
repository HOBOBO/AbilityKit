using AbilityKit.Core.Eventing;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 接收触发器注册、条件评估、动作执行和短路过程中的同步通知。
    /// </summary>
    /// <remarks>
    /// <see cref="TriggerRunner{TCtx}"/> 在派发线程上调用这些通知。部分通知会隔离并记录异常，但不是所有回调都受保护，实现不应依赖抛异常来控制派发。
    /// </remarks>
    public interface ITriggerLifecycle<TCtx>
    {
        /// <summary>
        /// 通知触发器已注册。由普通 TriggerRunner 调用时，异常只记日志，不阻止注册句柄返回。
        /// </summary>
        void OnRegistered<TArgs>(EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase, int priority, long order);

        /// <summary>
        /// 通知触发器已从注册列表移除。由普通 TriggerRunner 调用时，异常只记日志，不阻止检查是否应解除总线订阅。
        /// </summary>
        void OnUnregistered<TArgs>(EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger);

        /// <summary>
        /// 运行器捕获到非空候选列表后、开始遍历之前调用；此回调的异常不由运行器隔离。
        /// </summary>
        void OnEventDispatching<TArgs>(EventKey<TArgs> key, in TArgs args);

        /// <summary>
        /// 事件派发完成后报告执行和短路计数，不用于控制派发。
        /// 由普通 TriggerRunner 调用时，回调异常只记日志，不改变已确定的传播结果。
        /// </summary>
        void OnEventDispatched<TArgs>(EventKey<TArgs> key, in TArgs args, int executedCount, int shortCircuitedCount);

        /// <summary>
        /// 调用触发器的条件求值之前发出通知。
        /// </summary>
        void OnBeforeEvaluate<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order);

        /// <summary>
        /// 条件求值正常返回后发出通知；返回假也会通知，求值抛出异常则不走此回调。
        /// </summary>
        void OnAfterEvaluate<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, bool result);

        /// <summary>
        /// 条件通过且运行器即将进入触发器的执行阶段时发出通知。
        /// </summary>
        void OnBeforeExecute<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order);

        /// <summary>
        /// 执行尝试结束且未因硬停止提前退出时发出通知；这不表示动作执行成功。
        /// </summary>
        void OnAfterExecute<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order);

        /// <summary>
        /// 报告某个触发器被跳过或执行链出现短路的原因，不用于决定传播策略。
        /// </summary>
        void OnShortCircuit<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, ShortCircuitReason reason);

        /// <summary>
        /// 报告发出方的执行范围切换；普通运行器不自动发出此通知。
        /// </summary>
        void OnScopeTransition(string fromScope, string toScope);

        /// <summary>
        /// 报告条件求值为真；普通运行器报告整次评估，不逐个枚举计划条件节点。
        /// </summary>
        /// <param name="key">事件键</param>
        /// <param name="args">事件参数</param>
        /// <param name="phase">优先级相位</param>
        /// <param name="priority">优先级</param>
        /// <param name="order">注册顺序</param>
        /// <param name="conditionId">条件标识；普通运行器报告零。</param>
        /// <param name="conditionName">条件的诊断名称；普通运行器报告触发器类型名。</param>
        void OnConditionPassed<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName);

        /// <summary>
        /// 报告条件未通过；普通运行器在条件返回假和求值抛出异常时均可通知。
        /// </summary>
        void OnConditionFailed<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int conditionId, string conditionName);

        /// <summary>
        /// 在动作开始前发出通知；普通运行器把整个触发器执行视为一个动作。
        /// </summary>
        /// <param name="key">事件键</param>
        /// <param name="args">事件参数</param>
        /// <param name="phase">优先级相位</param>
        /// <param name="priority">优先级</param>
        /// <param name="order">注册顺序</param>
        /// <param name="actionId">行为节点标识（由触发器定义，用于定位具体行为）</param>
        /// <param name="actionName">行为节点名称（用于调试）</param>
        /// <param name="actionIndex">当前行为在行为列表中的索引</param>
        /// <param name="totalActions">行为总数</param>
        void OnActionExecuting<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions);

        /// <summary>
        /// 报告动作执行完成或被执行控制中断；收到通知不等于动作成功。
        /// </summary>
        /// <param name="key">事件键</param>
        /// <param name="args">事件参数</param>
        /// <param name="phase">优先级相位</param>
        /// <param name="priority">优先级</param>
        /// <param name="order">注册顺序</param>
        /// <param name="actionId">行为节点标识</param>
        /// <param name="actionName">行为节点名称</param>
        /// <param name="actionIndex">当前行为在行为列表中的索引</param>
        /// <param name="totalActions">行为总数</param>
        /// <param name="wasInterrupted">是否被 ExecutionControl 中断</param>
        void OnActionExecuted<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, bool wasInterrupted);

        /// <summary>
        /// 报告动作执行抛出的异常；普通运行器将异常消息作为诊断文本传入。
        /// </summary>
        void OnActionFailed<TArgs>(EventKey<TArgs> key, in TArgs args, int phase, int priority, long order, int actionId, string actionName, int actionIndex, int totalActions, string errorMessage);
    }
}

using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using System.Linq;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// TriggerPlan 主线执行节点 DSL。
    /// 用于替代 Runtime/Executable 中的旧行为构建入口。
    /// </summary>
    public static class TriggerPlanExecutableDsl
    {
        /// <summary>
        /// 从调用描述或动作标识及参数构造动作叶子；不绑定委托或执行参数求值。
        /// </summary>
        public static ActionCallTriggerPlanExecutable Action(ActionCallPlan action, ITriggerPlanCondition condition = null, float weight = 1f)
        {
            if (action.Equals(default(ActionCallPlan)))
                throw new ArgumentException("ActionCallPlan cannot be empty.", nameof(action));

            return new ActionCallTriggerPlanExecutable(action, condition: condition, weight: weight);
        }

        /// <summary>
        /// 从调用描述或动作标识及参数构造动作叶子；不绑定委托或执行参数求值。
        /// </summary>
        public static ActionCallTriggerPlanExecutable Action(ActionId actionId, ITriggerPlanCondition condition = null, float weight = 1f)
            => Action(new ActionCallPlan(actionId), condition, weight);

        /// <summary>
        /// 从调用描述或动作标识及参数构造动作叶子；不绑定委托或执行参数求值。
        /// </summary>
        public static ActionCallTriggerPlanExecutable Action(ActionId actionId, NumericValueRef arg0, ITriggerPlanCondition condition = null, float weight = 1f)
            => Action(new ActionCallPlan(actionId, arg0), condition, weight);

        /// <summary>
        /// 从调用描述或动作标识及参数构造动作叶子；不绑定委托或执行参数求值。
        /// </summary>
        public static ActionCallTriggerPlanExecutable Action(ActionId actionId, NumericValueRef arg0, NumericValueRef arg1, ITriggerPlanCondition condition = null, float weight = 1f)
            => Action(new ActionCallPlan(actionId, arg0, arg1), condition, weight);

        /// <summary>
        /// 从调用描述或动作标识及参数构造动作叶子；不绑定委托或执行参数求值。
        /// </summary>
        public static ActionCallTriggerPlanExecutable Action(ActionId actionId, double arg0, ITriggerPlanCondition condition = null, float weight = 1f)
            => Action(new ActionCallPlan(actionId, arg0), condition, weight);

        /// <summary>
        /// 从调用描述或动作标识及参数构造动作叶子；不绑定委托或执行参数求值。
        /// </summary>
        public static ActionCallTriggerPlanExecutable Action(ActionId actionId, double arg0, double arg1, ITriggerPlanCondition condition = null, float weight = 1f)
            => Action(new ActionCallPlan(actionId, arg0, arg1), condition, weight);

        /// <summary>
        /// 用具名参数构造动作叶子；命名参数在动作执行时解析。
        /// </summary>
        public static ActionCallTriggerPlanExecutable ActionArgs(ActionId actionId, Dictionary<string, ActionArgValue> args, ITriggerPlanCondition condition = null, float weight = 1f)
            => Action(ActionCallPlan.WithArgs(actionId, args), condition, weight);

        /// <summary>
        /// 构造按顺序执行的子树，失败提前返回，跳过不阻断后续节点。
        /// </summary>
        public static SequenceTriggerPlanExecutable Sequence(params ITriggerPlanExecutable[] children)
            => Sequence(children, null, 1f);

        /// <summary>
        /// 构造按顺序执行的子树，失败提前返回，跳过不阻断后续节点。
        /// </summary>
        public static SequenceTriggerPlanExecutable Sequence(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            => new SequenceTriggerPlanExecutable(children ?? Array.Empty<ITriggerPlanExecutable>(), condition, weight);

        /// <summary>
        /// 构造按顺序尝试的选择子树；只在分支跳过时尝试下一分支。
        /// </summary>
        public static SelectorTriggerPlanExecutable Selector(params ITriggerPlanExecutable[] children)
            => Selector(children, null, 1f);

        /// <summary>
        /// 构造按顺序尝试的选择子树；只在分支跳过时尝试下一分支。
        /// </summary>
        public static SelectorTriggerPlanExecutable Selector(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            => new SelectorTriggerPlanExecutable(children ?? Array.Empty<ITriggerPlanExecutable>(), condition, weight);

        /// <summary>
        /// 构造同步遍历的并列子树，不启动线程或并发任务。
        /// </summary>
        public static ParallelTriggerPlanExecutable Parallel(params ITriggerPlanExecutable[] children)
            => Parallel(children, null, 1f);

        /// <summary>
        /// 构造同步遍历的并列子树，不启动线程或并发任务。
        /// </summary>
        public static ParallelTriggerPlanExecutable Parallel(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            => new ParallelTriggerPlanExecutable(children ?? Array.Empty<ITriggerPlanExecutable>(), condition, weight);

        /// <summary>
        /// 构造加权随机分支；执行时从上下文取随机源。
        /// </summary>
        public static RandomTriggerPlanExecutable Random(params ITriggerPlanExecutable[] children)
            => Random(children, null, 1f);

        /// <summary>
        /// 构造加权随机分支；执行时从上下文取随机源。
        /// </summary>
        public static RandomTriggerPlanExecutable Random(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            => new RandomTriggerPlanExecutable(children ?? Array.Empty<ITriggerPlanExecutable>(), condition, weight);

        /// <summary>
        /// 加权随机选择的别名，只尝试抽中的子节点。
        /// </summary>
        public static RandomTriggerPlanExecutable RandomSelector(params ITriggerPlanExecutable[] children)
            => Random(children);

        /// <summary>
        /// 加权随机选择的别名，只尝试抽中的子节点。
        /// </summary>
        public static RandomTriggerPlanExecutable RandomSelector(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            => Random(children, condition, weight);

        /// <summary>
        /// 将布尔表达式描述包装为执行树条件；求值发生在执行期间。
        /// </summary>
        public static ITriggerPlanCondition Condition(PredicateExprPlan predicate)
            => new PredicateExprTriggerPlanCondition(predicate);

        /// <summary>
        /// 将布尔表达式描述包装为执行树条件；求值发生在执行期间。
        /// </summary>
        public static ITriggerPlanCondition Condition(PredicateExprBuilder builder)
            => builder == null ? null : Condition(builder.Build());

        /// <summary>
        /// 构造始终返回给定布尔值的条件。
        /// </summary>
        public static ITriggerPlanCondition ConstCondition(bool value)
            => Condition(PredicateExprDsl.Const(value));

        /// <summary>
        /// 构造对两个待解析数值执行指定比较的条件。
        /// </summary>
        public static ITriggerPlanCondition CompareCondition(ECompareOp op, NumericValueRef left, NumericValueRef right)
            => Condition(PredicateExprDsl.Compare(op, left, right));

        /// <summary>
        /// 构造比较两个数值是否相等的条件。
        /// </summary>
        public static ITriggerPlanCondition EqCondition(NumericValueRef left, NumericValueRef right)
            => CompareCondition(ECompareOp.Equal, left, right);

        /// <summary>
        /// 构造比较两个数值是否不等的条件。
        /// </summary>
        public static ITriggerPlanCondition NeCondition(NumericValueRef left, NumericValueRef right)
            => CompareCondition(ECompareOp.NotEqual, left, right);

        /// <summary>
        /// 构造左值严格大于右值的条件。
        /// </summary>
        public static ITriggerPlanCondition GtCondition(NumericValueRef left, NumericValueRef right)
            => CompareCondition(ECompareOp.GreaterThan, left, right);

        /// <summary>
        /// 构造左值大于或等于右值的条件。
        /// </summary>
        public static ITriggerPlanCondition GeCondition(NumericValueRef left, NumericValueRef right)
            => CompareCondition(ECompareOp.GreaterThanOrEqual, left, right);

        /// <summary>
        /// 构造左值严格小于右值的条件。
        /// </summary>
        public static ITriggerPlanCondition LtCondition(NumericValueRef left, NumericValueRef right)
            => CompareCondition(ECompareOp.LessThan, left, right);

        /// <summary>
        /// 构造左值小于或等于右值的条件。
        /// </summary>
        public static ITriggerPlanCondition LeCondition(NumericValueRef left, NumericValueRef right)
            => CompareCondition(ECompareOp.LessThanOrEqual, left, right);

        /// <summary>
        /// 构造限定次数的同步循环，不登记定时任务。
        /// </summary>
        public static RepeatTriggerPlanExecutable Repeat(ITriggerPlanExecutable child, int count, ITriggerPlanCondition condition = null, float weight = 1f)
            => new RepeatTriggerPlanExecutable(child, count, condition, weight);

        /// <summary>
        /// 构造每轮前判断终止条件的循环，使用轮数上限防止无限执行。
        /// </summary>
        public static UntilTriggerPlanExecutable Until(ITriggerPlanExecutable child, ITriggerPlanCondition untilCondition, int maxIterations, ITriggerPlanCondition guardCondition = null, float weight = 1f)
            => new UntilTriggerPlanExecutable(child, untilCondition, maxIterations, guardCondition, weight);

        /// <summary>
        /// 构造互斥分支，区分外层进入条件和分支选择条件。
        /// </summary>
        public static IfTriggerPlanExecutable If(ITriggerPlanCondition branchCondition, ITriggerPlanExecutable thenBranch, ITriggerPlanExecutable elseBranch = null, ITriggerPlanCondition guardCondition = null, float weight = 1f)
            => new IfTriggerPlanExecutable(branchCondition, thenBranch, elseBranch, guardCondition, weight);

        /// <summary>
        /// 构造将正常返回的子节点状态转换为成功的包装节点。
        /// </summary>
        public static SucceedTriggerPlanExecutable Succeed(ITriggerPlanExecutable child = null, ITriggerPlanCondition condition = null, float weight = 1f)
            => new SucceedTriggerPlanExecutable(child, condition, weight);

        /// <summary>
        /// 显式成功节点的工厂别名，仍受节点进入条件控制。
        /// </summary>
        public static SucceedTriggerPlanExecutable Success(ITriggerPlanExecutable child = null, ITriggerPlanCondition condition = null, float weight = 1f)
            => Succeed(child, condition, weight);

        /// <summary>
        /// 构造显式成功包装节点，不将子节点异常转换为成功。
        /// </summary>
        public static SucceedTriggerPlanExecutable AlwaysSuccess(ITriggerPlanExecutable child = null, ITriggerPlanCondition condition = null, float weight = 1f)
            => Succeed(child, condition, weight);

        /// <summary>
        /// 构造无子节点的成功节点，进入后返回零计数成功。
        /// </summary>
        public static SucceedTriggerPlanExecutable NoOp(ITriggerPlanCondition condition = null, float weight = 1f)
            => Succeed(null, condition, weight);

        /// <summary>
        /// 构造执行可选子节点后以给定原因报告失败的节点。
        /// </summary>
        public static FailTriggerPlanExecutable Fail(string reason = null, ITriggerPlanExecutable child = null, ITriggerPlanCondition condition = null, float weight = 1f)
            => new FailTriggerPlanExecutable(child, reason, condition, weight);

        /// <summary>
        /// 显式失败节点的工厂别名，仍受节点进入条件控制。
        /// </summary>
        public static FailTriggerPlanExecutable Failure(string reason = null, ITriggerPlanExecutable child = null, ITriggerPlanCondition condition = null, float weight = 1f)
            => Fail(reason, child, condition, weight);

        /// <summary>
        /// 构造进入后报告配置失败原因的包装节点。
        /// </summary>
        public static FailTriggerPlanExecutable AlwaysFail(string reason = null, ITriggerPlanExecutable child = null, ITriggerPlanCondition condition = null, float weight = 1f)
            => Fail(reason, child, condition, weight);

        /// <summary>
        /// 构造互换子节点成功与失败、保留跳过的包装节点。
        /// </summary>
        public static InvertTriggerPlanExecutable Invert(ITriggerPlanExecutable child, ITriggerPlanCondition condition = null, float weight = 1f)
            => new InvertTriggerPlanExecutable(child, condition, weight);

        /// <summary>
        /// 结果反转节点的工厂别名，不将跳过结果变成成功。
        /// </summary>
        public static InvertTriggerPlanExecutable Not(ITriggerPlanExecutable child, ITriggerPlanCondition condition = null, float weight = 1f)
            => Invert(child, condition, weight);

        /// <summary>
        /// 包装待调度子节点；构造期间不登记任务，间隔以毫秒计。
        /// </summary>
        public static ScheduledTriggerPlanExecutable Scheduled(
            ITriggerPlanExecutable child,
            EScheduleMode scheduleMode,
            float intervalMs = 0f,
            int maxExecutions = -1,
            bool canBeInterrupted = true,
            ITriggerPlanCondition condition = null,
            float weight = 1f)
            => new ScheduledTriggerPlanExecutable(child, scheduleMode, intervalMs, maxExecutions, canBeInterrupted, condition, weight);

        /// <summary>
        /// 构造由执行树调度器进行一次延迟执行的节点，延迟以毫秒计。
        /// </summary>
        public static ScheduledTriggerPlanExecutable Timed(ITriggerPlanExecutable child, float delayMs, ITriggerPlanCondition condition = null, float weight = 1f)
            => Scheduled(child, EScheduleMode.Timed, delayMs, 1, true, condition, weight);

        /// <summary>
        /// 构造按毫秒间隔重复推进的调度节点。
        /// </summary>
        public static ScheduledTriggerPlanExecutable Periodic(ITriggerPlanExecutable child, float intervalMs, int maxExecutions = -1, bool canBeInterrupted = true, ITriggerPlanCondition condition = null, float weight = 1f)
            => Scheduled(child, EScheduleMode.Periodic, intervalMs, maxExecutions, canBeInterrupted, condition, weight);

        /// <summary>
        /// 构造按持续模式提交给调度器的节点，不主动启动循环。
        /// </summary>
        public static ScheduledTriggerPlanExecutable Continuous(ITriggerPlanExecutable child, float intervalMs = 0f, int maxExecutions = -1, bool canBeInterrupted = true, ITriggerPlanCondition condition = null, float weight = 1f)
            => Scheduled(child, EScheduleMode.Continuous, intervalMs, maxExecutions, canBeInterrupted, condition, weight);

        /// <summary>
        /// 构造由宿主显式推进的调度节点。
        /// </summary>
        public static ScheduledTriggerPlanExecutable External(ITriggerPlanExecutable child, ITriggerPlanCondition condition = null, float weight = 1f)
            => Scheduled(child, EScheduleMode.External, 0f, -1, true, condition, weight);

        /// <summary>
        /// 包装子节点和指定类别的元数据，不由包装器解释业务效果。
        /// </summary>
        public static MetadataTriggerPlanExecutable Metadata(
            ITriggerPlanExecutable child,
            ETriggerPlanMetadataKind metadataKind,
            IReadOnlyDictionary<string, string> values = null,
            ITriggerPlanCondition condition = null,
            float weight = 1f)
            => new MetadataTriggerPlanExecutable(child, metadataKind, values, condition, weight);

        /// <summary>
        /// 构造标签元数据包装节点，不直接更改标签状态。
        /// </summary>
        public static MetadataTriggerPlanExecutable Tags(ITriggerPlanExecutable child, params string[] tags)
            => Metadata(child, ETriggerPlanMetadataKind.Tags, ToValues("tag", tags));

        /// <summary>
        /// 构造叠层元数据包装节点，不直接计算叠层。
        /// </summary>
        public static MetadataTriggerPlanExecutable Stack(ITriggerPlanExecutable child, int initialStack = 1, float stackMultiplier = 1f)
            => Metadata(child, ETriggerPlanMetadataKind.Stack, new Dictionary<string, string>
            {
                ["initialStack"] = Math.Max(1, initialStack).ToString(),
                ["stackMultiplier"] = stackMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });

        /// <summary>
        /// 构造层级元数据包装节点，不改变子节点执行顺序。
        /// </summary>
        public static MetadataTriggerPlanExecutable Hierarchy(ITriggerPlanExecutable child, int? parentId = null)
            => Metadata(child, ETriggerPlanMetadataKind.Hierarchy, parentId.HasValue
                ? new Dictionary<string, string> { ["parentId"] = parentId.Value.ToString() }
                : null);

        /// <summary>
        /// 构造能力元数据包装节点，不判定宿主权限。
        /// </summary>
        public static MetadataTriggerPlanExecutable Capability(ITriggerPlanExecutable child, string capabilityNamespace, string capabilityName)
            => Metadata(child, ETriggerPlanMetadataKind.Capability, new Dictionary<string, string>
            {
                ["namespace"] = capabilityNamespace ?? string.Empty,
                ["name"] = capabilityName ?? string.Empty,
            });

        /// <summary>
        /// 构造持续时间元数据包装节点，本身不启动计时器。
        /// </summary>
        public static MetadataTriggerPlanExecutable Duration(ITriggerPlanExecutable child, float durationMs, bool autoStart = true)
            => Metadata(child, ETriggerPlanMetadataKind.Duration, new Dictionary<string, string>
            {
                ["durationMs"] = Math.Max(0f, durationMs).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["autoStart"] = autoStart ? "true" : "false",
            });

        /// <summary>
        /// 构造持续行为的描述包装节点，不进行调度登记。
        /// </summary>
        public static MetadataTriggerPlanExecutable ContinuousMetadata(ITriggerPlanExecutable child, string continuationId = null)
            => Metadata(child, ETriggerPlanMetadataKind.Continuous, string.IsNullOrEmpty(continuationId)
                ? null
                : new Dictionary<string, string> { ["continuationId"] = continuationId });

        /// <summary>
        /// 构造修饰器元数据包装节点，不应用修饰器。
        /// </summary>
        public static MetadataTriggerPlanExecutable Modifiers(ITriggerPlanExecutable child, params string[] modifierIds)
            => Metadata(child, ETriggerPlanMetadataKind.Modifiers, ToValues("modifier", modifierIds));

        private static Dictionary<string, string> ToValues(string prefix, string[] values)
        {
            if (values == null || values.Length == 0)
                return null;

            return values
                .Where(value => !string.IsNullOrEmpty(value))
                .Select((value, index) => new { Key = prefix + index, Value = value })
                .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
        }
    }
}

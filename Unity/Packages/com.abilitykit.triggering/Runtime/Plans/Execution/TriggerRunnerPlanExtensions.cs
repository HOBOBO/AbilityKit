using System;
using System.Reflection;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 为每次计划订阅装配宿主的类型化包装，不负责事件通道转换或订阅生命周期。
    /// </summary>
    public interface ITriggerPlanDecorator<TCtx>
    {
        /// <summary>
        /// 包装当前注册独享的计划执行器，返回非空触发器。
        /// 包装应保留计划标识及表现通知，并通过同一执行器评估和执行，不共享其他注册的执行状态。
        /// </summary>
        ITrigger<TArgs, TCtx> Decorate<TArgs>(PlannedTrigger<TArgs, TCtx> trigger);
    }

    /// <summary>
    /// 将已构造的计划绑定到运行器的事件注册入口。
    /// </summary>
    public static class TriggerRunnerPlanExtensions
    {
        private static readonly MethodInfo RegisterPlanAsMethod = typeof(TriggerRunnerPlanExtensions).GetMethod(nameof(RegisterPlanAs), BindingFlags.NonPublic | BindingFlags.Static);

        /// <summary>
        /// 按计划的阶段和优先级注册类型化事件；只核对调度装配，不执行计划校验。
        /// </summary>
        /// <returns>由调用方持有并释放的当前注册句柄。</returns>
        /// <exception cref="InvalidOperationException">计划含非即时动作而运行器没有扁平动作登记实现；不会新增订阅。</exception>
        public static IDisposable RegisterPlan<TArgs, TCtx>(this TriggerRunner<TCtx> runner, EventKey<TArgs> key, in TriggerPlan<TArgs> plan)
            => RegisterPlanCore(runner, key, in plan, null);

        /// <summary>
        /// 按类型化事件注册计划，非空执行根取代扁平动作列表，保留计划的谓词、阶段、优先级和执行控制。
        /// 空执行根使用普通扁平计划装配；调用方负责执行根的校验和生命周期。
        /// </summary>
        public static IDisposable RegisterPlan<TArgs, TCtx>(this TriggerRunner<TCtx> runner, EventKey<TArgs> key,
            in TriggerPlan<TArgs> plan, ITriggerPlanExecutable executionRoot) where TCtx : class
            => RegisterPlanCore(runner, key, in plan, CreateExecutionRoot<TArgs, TCtx>(executionRoot));

        /// <summary>
        /// 装配类型化计划及可选执行根，再由宿主包装其执行器；包装为空时使用原执行器。
        /// 阶段、优先级和订阅句柄仍由统一注册入口管理。
        /// </summary>
        public static IDisposable RegisterPlan<TArgs, TCtx>(this TriggerRunner<TCtx> runner, EventKey<TArgs> key,
            in TriggerPlan<TArgs> plan, ITriggerPlanExecutable executionRoot, ITriggerPlanDecorator<TCtx> decorator) where TCtx : class
            => RegisterPlanCore(runner, key, in plan, CreateExecutionRoot<TArgs, TCtx>(executionRoot), decorator);

        private static IDisposable RegisterPlanCore<TArgs, TCtx>(TriggerRunner<TCtx> runner, EventKey<TArgs> key,
            in TriggerPlan<TArgs> plan, PlannedTrigger<TArgs, TCtx>.ExecutionRootDelegate executionRoot,
            ITriggerPlanDecorator<TCtx> decorator = null)
        {
            if (runner == null) throw new ArgumentNullException(nameof(runner));
            if (executionRoot == null && !runner.HasFlatActionScheduler)
            {
                var actionIndex = PlannedTrigger<TArgs, TCtx>.FindFirstScheduledAction(plan.Actions);
                if (actionIndex >= 0)
                    throw PlannedTrigger<TArgs, TCtx>.MissingScheduler(in plan, actionIndex);
            }

            var trigger = new PlannedTrigger<TArgs, TCtx>(in plan, executionRoot);
            var registeredTrigger = decorator == null ? trigger : decorator.Decorate(trigger);
            return runner.Register(key, registeredTrigger, plan.Phase, plan.Priority);
        }

        /// <summary>
        /// 使用宿主已解析的载荷类型动态绑定计划，沿用类型化入口的调度装配检查。
        /// </summary>
        /// <remarks>
        /// 此入口运行时构造泛型方法；载荷类型在 AOT 环境中的可用性由宿主验证。
        /// </remarks>
        /// <returns>由调用方持有并释放的当前注册句柄。</returns>
        public static IDisposable RegisterPlan<TCtx>(this TriggerRunner<TCtx> runner, int eventId, Type argsType, in TriggerPlan<object> plan)
            => RegisterDynamicPlan(runner, eventId, argsType, in plan, null);

        /// <summary>
        /// 使用宿主解析的通道类型动态注册计划及可选执行根；沿用类型化入口的有效分支装配检查。
        /// </summary>
        /// <remarks>
        /// 此入口与普通动态计划共用泛型转换；载荷类型在 AOT 环境中的可用性仍由宿主验证。
        /// </remarks>
        public static IDisposable RegisterPlan<TCtx>(this TriggerRunner<TCtx> runner, int eventId, Type argsType,
            in TriggerPlan<object> plan, ITriggerPlanExecutable executionRoot) where TCtx : class
            => RegisterDynamicPlan(runner, eventId, argsType, in plan, CreateExecutionRoot<object, TCtx>(executionRoot));

        /// <summary>
        /// 动态解析计划的类型化执行器，并应用宿主包装；与类型化注册共用有效分支的装配检查。
        /// </summary>
        /// <remarks>
        /// 宿主仍负责运行时载荷类型在 AOT 环境中的可用性、包装的执行语义和释放注册句柄。
        /// </remarks>
        public static IDisposable RegisterPlan<TCtx>(this TriggerRunner<TCtx> runner, int eventId, Type argsType,
            in TriggerPlan<object> plan, ITriggerPlanExecutable executionRoot, ITriggerPlanDecorator<TCtx> decorator) where TCtx : class
            => RegisterDynamicPlan(runner, eventId, argsType, in plan, CreateExecutionRoot<object, TCtx>(executionRoot), decorator);

        private static IDisposable RegisterDynamicPlan<TCtx>(TriggerRunner<TCtx> runner, int eventId, Type argsType,
            in TriggerPlan<object> plan, PlannedTrigger<object, TCtx>.ExecutionRootDelegate executionRoot,
            ITriggerPlanDecorator<TCtx> decorator = null)
        {
            if (runner == null) throw new ArgumentNullException(nameof(runner));
            if (argsType == null) throw new ArgumentNullException(nameof(argsType));
            if (eventId == 0) throw new ArgumentException("Event id must be non-zero.", nameof(eventId));
            if (RegisterPlanAsMethod == null) throw new MissingMethodException(nameof(TriggerRunnerPlanExtensions), nameof(RegisterPlanAs));

            try
            {
                var mi = RegisterPlanAsMethod.MakeGenericMethod(argsType, typeof(TCtx));
                return (IDisposable)mi.Invoke(null, new object[] { runner, eventId, plan, executionRoot, decorator });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static IDisposable RegisterPlanAs<TArgs, TCtx>(TriggerRunner<TCtx> runner, int eventId, TriggerPlan<object> plan,
            PlannedTrigger<object, TCtx>.ExecutionRootDelegate executionRoot, ITriggerPlanDecorator<TCtx> decorator)
        {
            var typedPlan = plan.AsArgs<TArgs>();
            var key = new EventKey<TArgs>(eventId);
            PlannedTrigger<TArgs, TCtx>.ExecutionRootDelegate typedRoot = null;
            if (executionRoot != null)
                typedRoot = (in TArgs args, in ExecCtx<TCtx> ctx) => executionRoot(args, in ctx);
            return RegisterPlanCore(runner, key, in typedPlan, typedRoot, decorator);
        }

        private static PlannedTrigger<TArgs, TCtx>.ExecutionRootDelegate CreateExecutionRoot<TArgs, TCtx>(ITriggerPlanExecutable root)
            where TCtx : class
        {
            if (root == null) return null;
            return (in TArgs args, in ExecCtx<TCtx> ctx) => root.Execute(args, in ctx);
        }
    }
}

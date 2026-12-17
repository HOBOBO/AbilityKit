using System;
using System.Reflection;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 装配普通全局事件和玩法事件的计划，不管理注册句柄的寿命。
    /// 有执行根时只执行该根；订阅通道由生产者契约决定。
    /// </summary>
    internal static class MobaGlobalEventPlanRegistration
    {
        private static readonly MethodInfo RegisterRootAsMethod = typeof(MobaGlobalEventPlanRegistration)
            .GetMethod(nameof(RegisterRootAs), BindingFlags.NonPublic | BindingFlags.Static);

        internal static IDisposable Register(
            TriggerRunner<IWorldResolver> runner, Type argsType, in TriggerPlanJsonDatabase.Record record)
        {
            var channelType = MobaTriggerEventCatalog.ResolveGlobalChannelType(record.EventName, argsType);
            if (record.ExecutionRoot == null)
            {
                return runner.RegisterPlan(record.EventId, channelType, record.Plan);
            }

            try
            {
                return (IDisposable)RegisterRootAsMethod.MakeGenericMethod(channelType).Invoke(null,
                    new object[] { runner, record.EventId, record.Plan, record.ExecutionRoot });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static IDisposable RegisterRootAs<TArgs>(
            TriggerRunner<IWorldResolver> runner, int eventId, TriggerPlan<object> plan,
            ITriggerPlanExecutable executionRoot)
        {
            var typedPlan = plan.AsArgs<TArgs>();
            var trigger = new PlannedTrigger<TArgs, IWorldResolver>(typedPlan,
                (in TArgs args, in ExecCtx<IWorldResolver> ctx) => executionRoot.Execute(args, in ctx));
            return runner.Register(new EventKey<TArgs>(eventId), trigger, typedPlan.Phase, typedPlan.Priority);
        }
    }
}

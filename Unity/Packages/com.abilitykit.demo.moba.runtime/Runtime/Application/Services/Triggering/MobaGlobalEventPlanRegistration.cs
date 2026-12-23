using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 装配普通全局事件和玩法事件的计划，不管理注册句柄的寿命。
    /// 有执行根时只执行该根；订阅通道由生产者契约决定。
    /// </summary>
    internal static class MobaGlobalEventPlanRegistration
    {
        internal static IDisposable Register(
            TriggerRunner<IWorldResolver> runner, Type argsType, in TriggerPlanJsonDatabase.Record record)
        {
            var channelType = MobaTriggerEventCatalog.ResolveGlobalSubscription(record.EventName, argsType).ChannelType;
            return runner.RegisterPlan(record.EventId, channelType, in record.Plan, record.ExecutionRoot);
        }
    }
}

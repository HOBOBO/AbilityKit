using AbilityKit.Ability.FrameSync;
using AbilityKit.Core.Logging;
using AbilityKit.Ability.World.DI;
using AbilityKit.Effect;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Triggering.Eventing;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 为技能运行时补齐未注册的基础世界服务，不覆盖宿主已有的注册。
    /// </summary>
    public sealed class DefaultWorldServicesModule : IWorldModule
    {
        /// <summary>
        /// 将世界时钟、帧时间和随机源注册为作用域服务；将日志服务、效果事件开关和事件总线注册为容器单例。
        /// </summary>
        /// <param name="builder">接收默认注册的世界容器构建器。</param>
        /// <remarks>
        /// 配置时只登记工厂；首次解析本模块提供的默认日志接收器时，工厂才会将进程级日志接收器设为不输出的实现。
        /// </remarks>
        public void Configure(WorldContainerBuilder builder)
        {
            builder.TryRegisterType<IWorldLogger, NullWorldLogger>(WorldLifetime.Singleton);
            builder.TryRegister<ILogSink>(WorldLifetime.Singleton, _ =>
            {
                Log.SetSink(NullLogSink.Instance);
                return NullLogSink.Instance;
            });
            builder.TryRegisterType<IWorldClock, WorldClock>(WorldLifetime.Scoped);
            builder.TryRegisterType<IFrameTime, FrameTime>(WorldLifetime.Scoped);
            builder.TryRegisterType<IWorldRandom, DefaultWorldRandom>(WorldLifetime.Scoped);
            builder.TryRegisterType<IEffectTriggeringSwitch, DefaultEffectTriggeringSwitch>(WorldLifetime.Singleton);
            builder.TryRegisterType<IEventBus, EventBus>(WorldLifetime.Singleton);
        }
    }
}

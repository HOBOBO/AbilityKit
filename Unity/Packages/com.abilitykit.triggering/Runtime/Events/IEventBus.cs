using System;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Eventing
{
    /// <summary>
    /// 以事件键及其载荷类型为边界的发布与订阅接口。
    /// </summary>
    public interface IEventBus
    {
        /// <summary>
        /// 发布载荷，不提供共享执行控制。
        /// </summary>
        void Publish<TArgs>(EventKey<TArgs> key, in TArgs args);
        /// <summary>
        /// 发布载荷，并传递调用方提供的执行控制。
        /// </summary>
        void Publish<TArgs>(EventKey<TArgs> key, in TArgs args, ExecutionControl control);
        /// <summary>
        /// 检查指定类型化事件是否有活动订阅。
        /// </summary>
        bool HasSubscribers<TArgs>(EventKey<TArgs> key);

        /// <summary>
        /// 订阅载荷通知；调用方负责释放句柄以取消订阅。
        /// </summary>
        IDisposable Subscribe<TArgs>(EventKey<TArgs> key, Action<TArgs> handler);
        /// <summary>
        /// 订阅载荷和执行控制通知；未提供控制时回调可收到空值。调用方负责释放句柄。
        /// </summary>
        IDisposable Subscribe<TArgs>(EventKey<TArgs> key, Action<TArgs, ExecutionControl> handler);
        /// <summary>
        /// 由宿主推进待派发事件；立即派发实现可以不执行操作。
        /// </summary>
        void Flush();
    }
}

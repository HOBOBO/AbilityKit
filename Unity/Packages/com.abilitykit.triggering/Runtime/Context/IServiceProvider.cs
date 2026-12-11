using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Runtime.Context
{
    /// <summary>
    /// 服务提供器接口
    /// 用于向 ActionContext 注入运行时服务
    /// </summary>
    public interface IServiceProvider
    {
        /// <summary>
        /// 获取服务实例
        /// </summary>
        object GetService(Type serviceType);

        /// <summary>
        /// 获取服务实例（泛型）
        /// </summary>
        T GetService<T>() where T : class;
    }

    /// <summary>
    /// 允许宿主在 Trigger Action 执行前后建立额外的作用域语义。
    /// </summary>
    public interface ITriggerActionExecutionScopeObserver
    {
        /// <summary>
        /// 报告已经开始动作作用域，并标记动作在计划中的索引和身份。
        /// </summary>
        void EnterActionExecution(int actionIndex, long actionId);
        /// <summary>
        /// 在离开动作作用域时报告是否正常完成，用于成对关闭观察状态。
        /// </summary>
        void ExitActionExecution(int actionIndex, long actionId, bool succeeded);
    }

    /// <summary>
    /// 服务提供器基类（简易实现）
    /// </summary>
    public abstract class ServiceProviderBase : IServiceProvider
    {
        private readonly Dictionary<Type, object> _services = new();

        /// <summary>
        /// 按服务类型登记或覆盖实例，保存引用而不是创建副本。
        /// </summary>
        protected void Register<TService>(TService instance) where TService : class
        {
            _services[typeof(TService)] = instance;
        }

        /// <summary>
        /// 按服务类型登记或覆盖实例，保存引用而不是创建副本。
        /// </summary>
        protected void Register(Type serviceType, object instance)
        {
            _services[serviceType] = instance;
        }

        /// <summary>
        /// 按请求类型查找已登记服务；无对应登记时返回空引用。
        /// </summary>
        public virtual object GetService(Type serviceType)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            return _services.TryGetValue(serviceType, out var service) ? service : null;
        }

        /// <summary>
        /// 按请求类型查找已登记服务；无对应登记时返回空引用。
        /// </summary>
        public T GetService<T>() where T : class
        {
            return (T)GetService(typeof(T));
        }
    }
}
